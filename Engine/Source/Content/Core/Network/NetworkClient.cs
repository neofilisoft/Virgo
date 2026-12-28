using System.Net;

namespace Virgo.Core.Network;

/// <summary>Client-side connection state.</summary>
public enum NetworkClientState
{
    Disconnected,
    Connecting,
    Authenticating,
    Joined,
    Failed
}

/// <summary>Raised once the server accepts the join request.</summary>
public sealed class NetworkJoinedEventArgs(NetworkJoinResult result) : EventArgs
{
    public NetworkJoinResult Result { get; } = result;
}

/// <summary>Raised when a snapshot arrives from the server.</summary>
public sealed class NetworkSnapshotEventArgs(NetworkSnapshot snapshot) : EventArgs
{
    public NetworkSnapshot Snapshot { get; } = snapshot;
}

/// <summary>Raised when the session ends, either by request or because the server dropped us.</summary>
public sealed class NetworkDisconnectedEventArgs(NetworkDisconnectReason reason, string message) : EventArgs
{
    public NetworkDisconnectReason Reason { get; } = reason;
    public string Message { get; } = message;
}

/// <summary>Client session: performs the join handshake, receives snapshots and sends input commands.</summary>
public sealed class NetworkClient : IAsyncDisposable
{
    private readonly INetworkTransport _transport;
    private readonly CancellationTokenSource _shutdown = new();
    private INetworkConnection? _connection;
    private Task? _receiveLoop;
    private int _sequence;
    private bool _disposed;

    public NetworkClient(INetworkTransport? transport = null)
        => _transport = transport ?? new TcpNetworkTransport();

    /// <summary>Correlates remote call replies with awaiting callers.</summary>
    public RemoteCallTracker RemoteCalls { get; } = new();

    public NetworkClientState State { get; private set; } = NetworkClientState.Disconnected;
    public NetworkJoinResult? JoinResult { get; private set; }
    public NetworkJoinRejection? Rejection { get; private set; }
    public int PlayerId => JoinResult?.PlayerId ?? 0;
    public NetworkSnapshot? LastSnapshot { get; private set; }
    public EndPoint? RemoteEndPoint => _connection?.RemoteEndPoint;
    public bool IsJoined => State == NetworkClientState.Joined && _connection is { IsConnected: true };

    public event EventHandler<NetworkJoinedEventArgs>? Joined;
    public event EventHandler<NetworkSnapshotEventArgs>? SnapshotReceived;
    public event EventHandler<NetworkDisconnectedEventArgs>? Disconnected;

    /// <summary>Connects, authenticates and waits for the server verdict. Returns null when the join fails.</summary>
    public async Task<NetworkJoinResult?> ConnectAsync(
        string host,
        int port,
        NetworkCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(credentials);
        credentials.Validate();
        if (State is NetworkClientState.Connecting or NetworkClientState.Authenticating or NetworkClientState.Joined)
            throw new InvalidOperationException("The client is already connected or connecting.");

        State = NetworkClientState.Connecting;
        Rejection = null;
        JoinResult = null;

        try
        {
            _connection = await _transport.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            State = NetworkClientState.Failed;
            Rejection = new NetworkJoinRejection(NetworkDisconnectReason.None, $"Connection failed: {exception.Message}");
            return null;
        }

        State = NetworkClientState.Authenticating;
        try
        {
            await _connection.SendAsync(BuildHello(credentials), cancellationToken).ConfigureAwait(false);
            await _connection.SendAsync(BuildAuthentication(credentials), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            State = NetworkClientState.Failed;
            Rejection = new NetworkJoinRejection(NetworkDisconnectReason.None, $"Handshake failed: {exception.Message}");
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        byte[]? verdict;
        try
        {
            verdict = await _connection.ReceiveAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            State = NetworkClientState.Failed;
            Rejection = new NetworkJoinRejection(NetworkDisconnectReason.Timeout, "The server did not answer the join request.");
            return null;
        }

        if (verdict is null)
        {
            State = NetworkClientState.Failed;
            Rejection = new NetworkJoinRejection(NetworkDisconnectReason.None, "The server closed the connection during authentication.");
            return null;
        }

        var type = NetworkFrameHeader.ReadType(verdict);
        if (type == NetworkMessageType.JoinRejected)
        {
            State = NetworkClientState.Failed;
            Rejection = ReadRejection(verdict);
            return null;
        }

        if (type != NetworkMessageType.JoinAccepted || !TryReadJoinAccepted(verdict, out var result))
        {
            State = NetworkClientState.Failed;
            Rejection = new NetworkJoinRejection(NetworkDisconnectReason.ProtocolViolation, "Unexpected server response to the join request.");
            return null;
        }

        JoinResult = result;
        State = NetworkClientState.Joined;
        _receiveLoop = Task.Run(() => ReceiveLoopAsync(_shutdown.Token), CancellationToken.None);
        Joined?.Invoke(this, new NetworkJoinedEventArgs(result));
        return result;
    }

    /// <summary>Sends a remote call and awaits the server reply.</summary>
    public async Task<(bool Success, string Error, byte[] Result)> CallAsync(int callId, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!IsJoined) return (false, "The client is not joined.", []);

        var (message, response) = RemoteCalls.Create(callId, arguments.Span);
        try
        {
            await _connection!.SendAsync(NetworkPayload.Frame(NetworkMessageType.RemoteCall, message.ToPayload()), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            await FailAsync(NetworkDisconnectReason.Timeout, "Sending a remote call failed.").ConfigureAwait(false);
            return (false, exception.Message, []);
        }

        var reply = await response.WaitAsync(cancellationToken).ConfigureAwait(false);
        return (reply.Success, reply.Error, reply.Result);
    }

    /// <summary>Sends a sealed packet stream produced by <see cref="PacketWriter"/> as one batched frame.</summary>
    public async Task<bool> SendBatchAsync(PacketWriter packets, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(packets);
        if (!IsJoined) return false;

        try
        {
            await _connection!.SendAsync(packets.ToFrame(), cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            await FailAsync(NetworkDisconnectReason.Timeout, "Sending a packet batch failed.").ConfigureAwait(false);
            return false;
        }
    }

    /// <summary>Queues one input command. Returns the sequence number used, or null when not joined.</summary>
    public async Task<int?> SendCommandAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!IsJoined) return null;

        int sequence = Interlocked.Increment(ref _sequence);
        byte[] frame = NetworkPayload.Frame(NetworkMessageType.InputCommand, writer =>
        {
            writer.Write(sequence);
            NetworkPayload.WriteBytes(writer, payload.Span);
        });

        try
        {
            await _connection!.SendAsync(frame, cancellationToken).ConfigureAwait(false);
            return sequence;
        }
        catch (Exception)
        {
            await FailAsync(NetworkDisconnectReason.Timeout, "Sending an input command failed.").ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>Sends a ping frame. Returns null when not joined or when the send fails.</summary>
    public async Task<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!IsJoined) return false;

        try
        {
            await _connection!.SendAsync(NetworkPayload.Frame(NetworkMessageType.Ping, ReadOnlySpan<byte>.Empty), cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Sends a disconnect notice and closes the connection.</summary>
    public async Task DisconnectAsync(NetworkDisconnectReason reason = NetworkDisconnectReason.ClientRequested)
    {
        if (_connection is null) return;

        try
        {
            var frame = NetworkPayload.Frame(NetworkMessageType.Disconnect, writer =>
            {
                writer.Write((byte)reason);
                NetworkPayload.WriteString(writer, string.Empty);
            });
            await _connection.SendAsync(frame, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception) { }

        await FailAsync(reason, "Client requested disconnect.").ConfigureAwait(false);
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            byte[]? frame;
            try
            {
                frame = await _connection!.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (NetworkProtocolException)
            {
                await FailAsync(NetworkDisconnectReason.ProtocolViolation, "The server sent a malformed message.").ConfigureAwait(false);
                return;
            }
            catch (Exception)
            {
                await FailAsync(NetworkDisconnectReason.Timeout, "The connection to the server was lost.").ConfigureAwait(false);
                return;
            }

            if (frame is null)
            {
                await FailAsync(NetworkDisconnectReason.ServerShutdown, "The server closed the connection.").ConfigureAwait(false);
                return;
            }

            var type = NetworkFrameHeader.ReadType(frame);
            if (type == NetworkMessageType.Snapshot)
            {
                NetworkSnapshot snapshot;
                try
                {
                    snapshot = NetworkSnapshot.FromPayload(frame.AsSpan(NetworkFrameHeader.Size));
                }
                catch (NetworkProtocolException)
                {
                    await FailAsync(NetworkDisconnectReason.ProtocolViolation, "A snapshot failed integrity validation.").ConfigureAwait(false);
                    return;
                }

                LastSnapshot = snapshot;
                SnapshotReceived?.Invoke(this, new NetworkSnapshotEventArgs(snapshot));
                continue;
            }

            if (type == NetworkMessageType.RemoteResponse)
            {
                RemoteResponseMessage response;
                try
                {
                    response = RemoteResponseMessage.FromPayload(frame.AsSpan(NetworkFrameHeader.Size));
                }
                catch (NetworkProtocolException)
                {
                    await FailAsync(NetworkDisconnectReason.ProtocolViolation, "A remote call reply was malformed.").ConfigureAwait(false);
                    return;
                }

                RemoteCalls.TryComplete(response);
                continue;
            }

            if (type == NetworkMessageType.Disconnect)
            {
                var details = ReadRejection(frame);
                await FailAsync(details.Reason, details.Message).ConfigureAwait(false);
                return;
            }
        }
    }

    private async Task FailAsync(NetworkDisconnectReason reason, string message)
    {
        bool wasJoined = State == NetworkClientState.Joined;
        if (State == NetworkClientState.Disconnected) return;
        State = NetworkClientState.Disconnected;

        var connection = _connection;
        _connection = null;
        if (connection is not null)
        {
            try { await connection.CloseAsync(reason).ConfigureAwait(false); } catch (Exception) { }
        }

        if (wasJoined || reason != NetworkDisconnectReason.ClientRequested)
            Disconnected?.Invoke(this, new NetworkDisconnectedEventArgs(reason, message));

        RemoteCalls.FailAll($"The session ended: {reason}.");
    }

    private static byte[] BuildHello(NetworkCredentials credentials) =>
        NetworkPayload.Frame(NetworkMessageType.Hello, writer =>
            NetworkPayload.WriteString(writer, credentials.ClientVersion));

    private static byte[] BuildAuthentication(NetworkCredentials credentials) =>
        NetworkPayload.Frame(NetworkMessageType.AuthenticationRequest, writer =>
        {
            NetworkPayload.WriteString(writer, credentials.PlayerName);
            bool hasToken = !string.IsNullOrEmpty(credentials.AccessToken);
            writer.Write(hasToken);
            if (hasToken) NetworkPayload.WriteString(writer, credentials.AccessToken);
            NetworkPayload.WriteString(writer, credentials.ClientVersion);
        });

    private static bool TryReadJoinAccepted(byte[] frame, out NetworkJoinResult result)
    {
        result = null!;
        try
        {
            using var reader = NetworkPayload.OpenReader(frame.AsSpan(NetworkFrameHeader.Size));
            int playerId = reader.ReadInt32();
            int tickRate = reader.ReadInt32();
            string serverName = NetworkPayload.ReadString(reader);
            result = new NetworkJoinResult(playerId, tickRate, serverName);
            return playerId > 0 && tickRate > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static NetworkJoinRejection ReadRejection(byte[] frame)
    {
        try
        {
            using var reader = NetworkPayload.OpenReader(frame.AsSpan(NetworkFrameHeader.Size));
            var reason = (NetworkDisconnectReason)reader.ReadByte();
            string message = reader.BaseStream.Position < reader.BaseStream.Length ? NetworkPayload.ReadString(reader) : string.Empty;
            return new NetworkJoinRejection(reason, message);
        }
        catch (Exception)
        {
            return new NetworkJoinRejection(NetworkDisconnectReason.ProtocolViolation, "Malformed rejection payload.");
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(NetworkClient));
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        if (IsJoined) await DisconnectAsync().ConfigureAwait(false);
        _shutdown.Cancel();

        if (_receiveLoop is not null)
        {
            try { await _receiveLoop.ConfigureAwait(false); } catch (Exception) { }
        }

        if (_connection is not null)
        {
            try { await _connection.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
            _connection = null;
        }

        State = NetworkClientState.Disconnected;
        _shutdown.Dispose();
    }
}

