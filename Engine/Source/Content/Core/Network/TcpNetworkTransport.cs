using System.Net;
using System.Net.Sockets;

namespace Virgo.Core.Network;

/// <summary>TCP transport: one reliable, ordered frame stream per connection.</summary>
public sealed class TcpNetworkTransport : INetworkTransport
{
    public NetworkTransportKind Kind => NetworkTransportKind.Tcp;

    public async Task<INetworkConnection> ConnectAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ValidatePort(port);

        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            return new TcpConnection(client);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public Task<INetworkListener> ListenAsync(int port, IPAddress? bindAddress = null, CancellationToken cancellationToken = default)
    {
        ValidatePort(port);
        var listener = new TcpListener(bindAddress ?? IPAddress.Any, port);
        listener.Start();
        var local = (IPEndPoint)listener.LocalEndpoint;
        return Task.FromResult<INetworkListener>(new TcpListenerAdapter(listener, local));
    }

    private static void ValidatePort(int port)
    {
        if (port is < IPEndPoint.MinPort or > IPEndPoint.MaxPort)
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
    }

    private sealed class TcpListenerAdapter : INetworkListener
    {
        private readonly TcpListener _listener;
        private int _nextId;

        public TcpListenerAdapter(TcpListener listener, IPEndPoint local)
        {
            _listener = listener;
            LocalEndPoint = local;
        }

        public bool IsListening => _listener.Server.IsBound;
        public EndPoint? LocalEndPoint { get; }

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            if (!_listener.Server.IsBound) _listener.Start();
            return Task.CompletedTask;
        }

        public async ValueTask<INetworkConnection?> AcceptAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                client.NoDelay = true;
                return new TcpConnection(client, Interlocked.Increment(ref _nextId));
            }
            catch (OperationCanceledException) { return null; }
            catch (ObjectDisposedException) { return null; }
            catch (SocketException) { return null; }
        }

        public ValueTask DisposeAsync()
        {
            try { _listener.Stop(); } catch (ObjectDisposedException) { }
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TcpConnection : INetworkConnection
    {
        private readonly TcpClient _client;
        private readonly SemaphoreSlim _sendGate = new(1, 1);
        private int _closed;

        public TcpConnection(TcpClient client, int connectionId = 1)
        {
            _client = client;
            ConnectionId = connectionId;
            RemoteEndPoint = SafeRemoteEndPoint(client);
        }

        public int ConnectionId { get; }
        public EndPoint? RemoteEndPoint { get; }
        public bool IsConnected => Volatile.Read(ref _closed) == 0 && _client.Connected;

        public async ValueTask SendAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken = default)
        {
            if (frame.Length < NetworkFrameHeader.Size)
                throw new ArgumentException("Frame is smaller than the header.", nameof(frame));
            if (!IsConnected) throw new IOException("The connection is closed.");

            await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var stream = _client.GetStream();
                await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _sendGate.Release();
            }
        }

        public async ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken = default)
        {
            NetworkStream stream;
            try
            {
                stream = _client.GetStream();
            }
            catch (InvalidOperationException)
            {
                return null;
            }

            var header = new byte[NetworkFrameHeader.Size];
            if (!await ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false)) return null;

            int payloadLength;
            try
            {
                payloadLength = NetworkFrameHeader.ReadPayloadLength(header);
            }
            catch (InvalidDataException exception)
            {
                throw new NetworkProtocolException(exception.Message, exception);
            }

            var frame = new byte[NetworkFrameHeader.Size + payloadLength];
            header.CopyTo(frame, 0);
            if (payloadLength > 0 &&
                !await ReadExactlyAsync(stream, frame.AsMemory(NetworkFrameHeader.Size), cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return frame;
        }

        private static async ValueTask<bool> ReadExactlyAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            int read = 0;
            while (read < buffer.Length)
            {
                int chunk;
                try
                {
                    chunk = await stream.ReadAsync(buffer[read..], cancellationToken).ConfigureAwait(false);
                }
                catch (IOException) { return false; }
                catch (ObjectDisposedException) { return false; }
                catch (SocketException) { return false; }
                if (chunk == 0) return false;
                read += chunk;
            }
            return true;
        }

        private static EndPoint? SafeRemoteEndPoint(TcpClient client)
        {
            try { return client.Client.RemoteEndPoint; }
            catch (Exception) { return null; }
        }

        public Task CloseAsync(NetworkDisconnectReason reason = NetworkDisconnectReason.ClientRequested)
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return Task.CompletedTask;
            try { _client.Close(); } catch (Exception) { }
            return Task.CompletedTask;
        }

        public async ValueTask DisposeAsync()
        {
            await CloseAsync().ConfigureAwait(false);
            _client.Dispose();
            _sendGate.Dispose();
        }
    }
}
