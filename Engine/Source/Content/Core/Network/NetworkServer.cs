using System.Net;

namespace Virgo.Core.Network;

/// <summary>Authoritative server session: accepts peers, runs the join handshake, replicates snapshots.</summary>
public sealed class NetworkServer : IAsyncDisposable
{
    private readonly NetworkServerOptions _options;
    private readonly INetworkTransport _transport;
    private readonly INetworkAuthenticator _authenticator;
    private readonly Dictionary<int, NetworkPeer> _peers = [];
    private readonly Dictionary<int, Task> _connectionTasks = [];
    private readonly CancellationTokenSource _shutdown = new();
    private INetworkListener? _listener;
    private Task? _acceptLoop;
    private Task? _snapshotLoop;
    private int _connectionIds;
    private bool _disposed;

    public NetworkServer(
        NetworkServerOptions? options = null,
        INetworkTransport? transport = null,
        INetworkAuthenticator? authenticator = null)
    {
        _options = (options ?? new NetworkServerOptions()).Validate();
        _transport = transport ?? new TcpNetworkTransport();
        _authenticator = authenticator ?? new SequentialNetworkAuthenticator();
    }

    public NetworkServerOptions Options => _options;
    public bool IsRunning => _listener is { IsListening: true } && !_shutdown.IsCancellationRequested;
    public int PlayerCount { get; private set; }
    public EndPoint? LocalEndPoint => _listener?.LocalEndPoint;
    public NetworkTransportKind Transport => _transport.Kind;
    public long CurrentTick { get; private set; }

    /// <summary>Builds the snapshot broadcast to every peer each tick. When null, no snapshots are sent.</summary>
    public Func<long, NetworkSnapshot>? SnapshotProvider { get; set; }

    /// <summary>Data-driven table of remote procedures clients may invoke.</summary>
    public RemoteCallRegistry RemoteCalls { get; } = new();

    /// <summary>Raised when a client calls an id that is not registered.</summary>
    public event EventHandler<NetworkCommandEventArgs>? UnknownRemoteCall;

    public event EventHandler<NetworkPeerEventArgs>? PeerJoined;
    public event EventHandler<NetworkPeerDisconnectedEventArgs>? PeerDisconnected;
    public event EventHandler<NetworkCommandEventArgs>? CommandReceived;

    public async Task StartAsync(int port, IPAddress? bindAddress = null, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (IsRunning) throw new InvalidOperationException("The server is already running.");

        _listener = await _transport.ListenAsync(port, bindAddress, cancellationToken).ConfigureAwait(false);
        await _listener.StartAsync(cancellationToken).ConfigureAwait(false);
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_shutdown.Token), CancellationToken.None);
    }

    /// <summary>Starts the fixed-rate replication loop driven by <see cref="SnapshotProvider"/>.</summary>
    public void StartSnapshotLoop()
    {
        ThrowIfDisposed();
        if (SnapshotProvider is null) throw new InvalidOperationException("Assign SnapshotProvider before starting replication.");
        _snapshotLoop ??= Task.Run(() => SnapshotLoopAsync(_shutdown.Token), CancellationToken.None);
    }

    public IReadOnlyList<NetworkPeer> GetPeers()
    {
        lock (_peers) return [.. _peers.Values];
    }

    public NetworkPeer? GetPeer(int playerId)
    {
        lock (_peers) return _peers.GetValueOrDefault(playerId);
    }

    /// <summary>Broadcasts one already-framed message to every peer; failing peers are dropped.</summary>
    public async Task BroadcastAsync(NetworkMessageType type, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var frame = NetworkPayload.Frame(type, payload.Span);
        foreach (var peer in GetPeers())
        {
            try
            {
                await peer.SendFrameAsync(frame, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                await RemovePeerAsync(peer, NetworkDisconnectReason.Timeout).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Sends one message to a single player. Returns false when the player is gone.</summary>
    public async Task<bool> SendToAsync(int playerId, NetworkMessageType type, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var peer = GetPeer(playerId);
        if (peer is null) return false;

        try
        {
            await peer.SendFrameAsync(NetworkPayload.Frame(type, payload.Span), cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            await RemovePeerAsync(peer, NetworkDisconnectReason.Timeout).ConfigureAwait(false);
            return false;
        }
    }

    /// <summary>Builds and broadcasts one snapshot, then advances <see cref="CurrentTick"/>.</summary>
    public async Task<NetworkSnapshot?> BroadcastSnapshotAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (SnapshotProvider is null || PlayerCount == 0) return null;

        var snapshot = SnapshotProvider(CurrentTick);
        await BroadcastAsync(NetworkMessageType.Snapshot, snapshot.ToPayload(), cancellationToken).ConfigureAwait(false);
        CurrentTick++;
        return snapshot;
    }

    public async Task DisconnectPeerAsync(int playerId, NetworkDisconnectReason reason, string message = "")
    {
        var peer = GetPeer(playerId);
        if (peer is null) return;

        try
        {
            await peer.SendFrameAsync(BuildDisconnect(reason, message), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception) { }

        await RemovePeerAsync(peer, reason).ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        var listener = _listener;
        if (listener is null) return;

        while (!cancellationToken.IsCancellationRequested)
        {
            INetworkConnection? connection;
            try
            {
                connection = await listener.AcceptAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) { break; }

            if (connection is null) break;

            int id = Interlocked.Increment(ref _connectionIds);
            var task = Task.Run(() => HandleConnectionAsync(connection, cancellationToken), CancellationToken.None);
            lock (_connectionTasks) _connectionTasks[id] = task;
            _ = task.ContinueWith(completed =>
            {
                lock (_connectionTasks) _connectionTasks.Remove(id);
                _ = completed.Exception;
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private async Task SnapshotLoopAsync(CancellationToken cancellationToken)
    {
        var interval = TimeSpan.FromSeconds(1.0 / _options.TickRate);
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await BroadcastSnapshotAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception) { }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task HandleConnectionAsync(INetworkConnection connection, CancellationToken cancellationToken)
    {
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        handshake.CancelAfter(_options.HandshakeTimeoutMs);

        NetworkPeer? peer = null;
        try
        {
            byte[]? hello = await connection.ReceiveAsync(handshake.Token).ConfigureAwait(false);
            if (hello is null ||
                NetworkFrameHeader.ReadType(hello) != NetworkMessageType.Hello ||
                !TryReadHandshakeString(hello, out _))
            {
                await RejectAsync(connection, NetworkDisconnectReason.ProtocolViolation, "Expected a hello frame.").ConfigureAwait(false);
                return;
            }

            byte[]? auth = await connection.ReceiveAsync(handshake.Token).ConfigureAwait(false);
            if (auth is null ||
                NetworkFrameHeader.ReadType(auth) != NetworkMessageType.AuthenticationRequest ||
                !TryReadCredentials(auth, out var credentials))
            {
                await RejectAsync(connection, NetworkDisconnectReason.ProtocolViolation, "Expected an authentication frame.").ConfigureAwait(false);
                return;
            }

            lock (_peers)
            {
                if (_peers.Count >= _options.MaxPlayers)
                {
                    _ = RejectAsync(connection, NetworkDisconnectReason.ServerFull, "The server is full.");
                    return;
                }
            }

            if (!_authenticator.TryAuthenticate(credentials, connection.RemoteEndPoint, out int playerId, out var rejection))
            {
                await RejectAsync(connection, rejection?.Reason ?? NetworkDisconnectReason.AuthenticationFailed,
                    rejection?.Message ?? "Authentication failed.").ConfigureAwait(false);
                return;
            }

            peer = new NetworkPeer(playerId, connection, credentials);
            lock (_peers)
            {
                if (!_peers.TryAdd(playerId, peer))
                {
                    peer = null;
                    _ = RejectAsync(connection, NetworkDisconnectReason.ProtocolViolation, "Duplicate player id.");
                    return;
                }
                PlayerCount = _peers.Count;
            }

            await peer.SendFrameAsync(BuildJoinAccepted(playerId), cancellationToken).ConfigureAwait(false);
            PeerJoined?.Invoke(this, new NetworkPeerEventArgs(peer));

            await ReceiveLoopAsync(peer, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (peer is not null) await RemovePeerAsync(peer, NetworkDisconnectReason.Timeout).ConfigureAwait(false);
            else await SafeCloseAsync(connection).ConfigureAwait(false);
        }
        catch (NetworkProtocolException)
        {
            if (peer is not null) await RemovePeerAsync(peer, NetworkDisconnectReason.ProtocolViolation).ConfigureAwait(false);
            else await SafeCloseAsync(connection).ConfigureAwait(false);
        }
        catch (Exception)
        {
            if (peer is not null) await RemovePeerAsync(peer, NetworkDisconnectReason.Timeout).ConfigureAwait(false);
            else await SafeCloseAsync(connection).ConfigureAwait(false);
        }
    }

    private async Task ReceiveLoopAsync(NetworkPeer peer, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            byte[]? frame;
            try
            {
                frame = await peer.Connection.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (NetworkProtocolException)
            {
                await RemovePeerAsync(peer, NetworkDisconnectReason.ProtocolViolation).ConfigureAwait(false);
                return;
            }
            catch (Exception)
            {
                await RemovePeerAsync(peer, NetworkDisconnectReason.Timeout).ConfigureAwait(false);
                return;
            }

            if (frame is null)
            {
                await RemovePeerAsync(peer, NetworkDisconnectReason.ClientRequested).ConfigureAwait(false);
                return;
            }

            peer.LastSeenUtc = DateTimeOffset.UtcNow;
            var type = NetworkFrameHeader.ReadType(frame);

            if (type == NetworkMessageType.InputCommand)
            {
                if (TryReadCommand(frame, out int sequence, out var payload))
                {
                    peer.LastReceivedSequence = sequence;
                    CommandReceived?.Invoke(this, new NetworkCommandEventArgs(peer, sequence, payload));
                }
                continue;
            }

            if (type == NetworkMessageType.RemoteCall)
            {
                await HandleRemoteCallAsync(peer, frame, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (type == NetworkMessageType.Batch)
            {
                if (!await HandleBatchAsync(peer, frame, cancellationToken).ConfigureAwait(false))
                {
                    await RemovePeerAsync(peer, NetworkDisconnectReason.ProtocolViolation).ConfigureAwait(false);
                    return;
                }
                continue;
            }

            if (type == NetworkMessageType.Ping)
            {
                try
                {
                    await peer.SendFrameAsync(
                        NetworkPayload.Frame(NetworkMessageType.Pong, frame.AsSpan(NetworkFrameHeader.Size)),
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    await RemovePeerAsync(peer, NetworkDisconnectReason.Timeout).ConfigureAwait(false);
                    return;
                }
                continue;
            }

            if (type == NetworkMessageType.Disconnect)
            {
                await RemovePeerAsync(peer, NetworkDisconnectReason.ClientRequested).ConfigureAwait(false);
                return;
            }

            await RemovePeerAsync(peer, NetworkDisconnectReason.ProtocolViolation).ConfigureAwait(false);
            return;
        }
    }

    private async Task HandleRemoteCallAsync(NetworkPeer peer, byte[] frame, CancellationToken cancellationToken)
    {
        RemoteCallMessage call;
        try
        {
            call = RemoteCallMessage.FromPayload(frame.AsSpan(NetworkFrameHeader.Size));
        }
        catch (NetworkProtocolException)
        {
            throw;
        }

        var context = new RemoteCallContext(peer.PlayerId, call.CallId, call.Sequence);
        var response = TryDispatchRemoteCall(context, call, out var responsePayload);
        await peer.SendFrameAsync(responsePayload, cancellationToken).ConfigureAwait(false);
        _ = response;
    }

    /// <summary>Dispatches one call and returns the framed response, raising <see cref="UnknownRemoteCall"/> when unregistered.</summary>
    public byte[] TryDispatchRemoteCall(in RemoteCallContext context, in RemoteCallMessage call, out byte[] responsePayload)
    {
        bool ok = RemoteCalls.TryDispatch(context, call.Arguments, out var result, out var error);
        if (!ok) UnknownRemoteCall?.Invoke(this, new NetworkCommandEventArgs(GetPeerOrNull(context.CallerPlayerId), call.Sequence, call.Arguments));

        var response = new RemoteResponseMessage(call.Sequence, ok, error, result);
        responsePayload = NetworkPayload.Frame(NetworkMessageType.RemoteResponse, response.ToPayload());
        return result;
    }

    private NetworkPeer GetPeerOrNull(int playerId) => GetPeer(playerId) is { } peer ? peer : null!;

    private async Task<bool> HandleBatchAsync(NetworkPeer peer, byte[] frame, CancellationToken cancellationToken)
    {
        var items = new List<BatchItem>(4);
        if (!TryDecodeBatch(frame.AsSpan(NetworkFrameHeader.Size), items)) return false;

        foreach (var item in items)
        {
            switch (item.Type)
            {
                case NetworkMessageType.InputCommand:
                    if (TryReadCommandPayload(item.Payload, out int sequence, out var payload))
                    {
                        peer.LastReceivedSequence = sequence;
                        CommandReceived?.Invoke(this, new NetworkCommandEventArgs(peer, sequence, payload));
                    }
                    break;

                case NetworkMessageType.RemoteCall:
                    await HandleRemoteCallAsync(peer, NetworkPayload.Frame(NetworkMessageType.RemoteCall, item.Payload), cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case NetworkMessageType.Ping:
                    await peer.SendFrameAsync(NetworkPayload.Frame(NetworkMessageType.Pong, ReadOnlySpan<byte>.Empty), cancellationToken)
                        .ConfigureAwait(false);
                    break;

                default:
                    return false;
            }
        }

        return true;
    }

    /// <summary>Decodes a packet stream into flat items. Kept synchronous because <see cref="PacketReader"/> is a ref struct.</summary>
    private static bool TryDecodeBatch(ReadOnlySpan<byte> packets, List<BatchItem> items)
    {
        var reader = new PacketReader(packets);
        try
        {
            while (reader.TryReadNext())
            {
                if (reader.Type is not (NetworkMessageType.InputCommand or NetworkMessageType.RemoteCall or NetworkMessageType.Ping))
                    return false;
                items.Add(new BatchItem(reader.Type, reader.Payload.ToArray()));
            }
        }
        catch (NetworkProtocolException)
        {
            return false;
        }

        return true;
    }

    private readonly record struct BatchItem(NetworkMessageType Type, byte[] Payload);

    private static bool TryReadCommandPayload(ReadOnlySpan<byte> payload, out int sequence, out byte[] data)
    {
        sequence = 0;
        data = [];
        try
        {
            using var reader = NetworkPayload.OpenReader(payload);
            sequence = reader.ReadInt32();
            data = NetworkPayload.ReadBytes(reader);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    internal async Task RemovePeerAsync(NetworkPeer peer, NetworkDisconnectReason reason)
    {
        bool removed;
        lock (_peers)
        {
            removed = _peers.Remove(peer.PlayerId);
            PlayerCount = _peers.Count;
        }
        if (!removed) return;

        try { await peer.Connection.CloseAsync(reason).ConfigureAwait(false); } catch (Exception) { }
        peer.DisposeSendGate();
        PeerDisconnected?.Invoke(this, new NetworkPeerDisconnectedEventArgs(peer, reason));
    }

    private static async Task SafeCloseAsync(INetworkConnection connection)
    {
        try { await connection.CloseAsync(NetworkDisconnectReason.ProtocolViolation).ConfigureAwait(false); } catch (Exception) { }
    }

    private static async Task RejectAsync(INetworkConnection connection, NetworkDisconnectReason reason, string message)
    {
        try
        {
            var frame = NetworkPayload.Frame(NetworkMessageType.JoinRejected, writer =>
            {
                writer.Write((byte)reason);
                NetworkPayload.WriteString(writer, message);
            });
            await connection.SendAsync(frame).ConfigureAwait(false);
        }
        catch (Exception) { }
        await SafeCloseAsync(connection).ConfigureAwait(false);
    }

    private static bool TryReadHandshakeString(byte[] frame, out string value)
    {
        value = string.Empty;
        try
        {
            using var reader = NetworkPayload.OpenReader(frame.AsSpan(NetworkFrameHeader.Size));
            value = NetworkPayload.ReadString(reader);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryReadCredentials(byte[] frame, out NetworkCredentials credentials)
    {
        credentials = null!;
        try
        {
            using var reader = NetworkPayload.OpenReader(frame.AsSpan(NetworkFrameHeader.Size));
            string playerName = NetworkPayload.ReadString(reader);
            bool hasToken = reader.BaseStream.Position < reader.BaseStream.Length && reader.ReadBoolean();
            string? token = hasToken ? NetworkPayload.ReadString(reader) : null;
            string version = reader.BaseStream.Position < reader.BaseStream.Length ? NetworkPayload.ReadString(reader) : "1.0.0";
            credentials = new NetworkCredentials(playerName, token, version);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool TryReadCommand(byte[] frame, out int sequence, out byte[] payload)
    {
        sequence = 0;
        payload = [];
        try
        {
            using var reader = NetworkPayload.OpenReader(frame.AsSpan(NetworkFrameHeader.Size));
            sequence = reader.ReadInt32();
            payload = NetworkPayload.ReadBytes(reader);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private byte[] BuildJoinAccepted(int playerId) =>
        NetworkPayload.Frame(NetworkMessageType.JoinAccepted, writer =>
        {
            writer.Write(playerId);
            writer.Write(_options.TickRate);
            NetworkPayload.WriteString(writer, _options.ServerName);
        });

    private static byte[] BuildDisconnect(NetworkDisconnectReason reason, string message) =>
        NetworkPayload.Frame(NetworkMessageType.Disconnect, writer =>
        {
            writer.Write((byte)reason);
            NetworkPayload.WriteString(writer, message);
        });

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(NetworkServer));
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        _shutdown.Cancel();
        if (_listener is not null) await _listener.DisposeAsync().ConfigureAwait(false);

        foreach (var loop in new[] { _acceptLoop, _snapshotLoop })
        {
            if (loop is null) continue;
            try { await loop.ConfigureAwait(false); } catch (Exception) { }
        }

        Task[] pending;
        lock (_connectionTasks) pending = [.. _connectionTasks.Values];
        try { await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
        catch (Exception) { }

        foreach (var peer in GetPeers())
        {
            try { await peer.Connection.CloseAsync(NetworkDisconnectReason.ServerShutdown).ConfigureAwait(false); } catch (Exception) { }
            peer.DisposeSendGate();
        }

        lock (_peers) _peers.Clear();
        PlayerCount = 0;
        _shutdown.Dispose();
    }
}
