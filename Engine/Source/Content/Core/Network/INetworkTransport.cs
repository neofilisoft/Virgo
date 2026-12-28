using System.Net;

namespace Virgo.Core.Network;

public enum NetworkTransportKind
{
    Tcp,
    Udp
}

/// <summary>A connected, message-framed channel to one remote peer.</summary>
public interface INetworkConnection : IAsyncDisposable
{
    int ConnectionId { get; }
    EndPoint? RemoteEndPoint { get; }
    bool IsConnected { get; }

    /// <summary>Queues one already-framed message (header + payload) for sending.</summary>
    ValueTask SendAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken = default);

    /// <summary>Waits for the next complete frame. Returns null when the peer closed the connection.</summary>
    ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken = default);

    Task CloseAsync(NetworkDisconnectReason reason = NetworkDisconnectReason.ClientRequested);
}

/// <summary>Accepts incoming connections and hands them out as <see cref="INetworkConnection"/>.</summary>
public interface INetworkListener : IAsyncDisposable
{
    bool IsListening { get; }
    EndPoint? LocalEndPoint { get; }
    Task StartAsync(CancellationToken cancellationToken = default);
    ValueTask<INetworkConnection?> AcceptAsync(CancellationToken cancellationToken = default);
}

/// <summary>Creates connections and listeners for one transport kind.</summary>
public interface INetworkTransport
{
    NetworkTransportKind Kind { get; }

    Task<INetworkConnection> ConnectAsync(string host, int port, CancellationToken cancellationToken = default);

    Task<INetworkListener> ListenAsync(int port, IPAddress? bindAddress = null, CancellationToken cancellationToken = default);
}
