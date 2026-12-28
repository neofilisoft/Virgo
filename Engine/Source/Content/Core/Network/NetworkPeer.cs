using System.Net;

namespace Virgo.Core.Network;

/// <summary>Server-side view of one joined player.</summary>
public sealed class NetworkPeer
{
    private readonly SemaphoreSlim _sendGate = new(1, 1);

    internal NetworkPeer(int playerId, INetworkConnection connection, NetworkCredentials credentials)
    {
        PlayerId = playerId;
        Connection = connection;
        Credentials = credentials;
        LastSeenUtc = DateTimeOffset.UtcNow;
    }

    public int PlayerId { get; }
    public INetworkConnection Connection { get; }
    public NetworkCredentials Credentials { get; }
    public EndPoint? RemoteEndPoint => Connection.RemoteEndPoint;
    public DateTimeOffset LastSeenUtc { get; internal set; }
    public long LastReceivedSequence { get; internal set; }

    internal async Task SendFrameAsync(byte[] frame, CancellationToken cancellationToken)
    {
        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Connection.SendAsync(frame, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    internal void DisposeSendGate() => _sendGate.Dispose();
}

/// <summary>Raised for every peer that completes the join handshake.</summary>
public sealed class NetworkPeerEventArgs(NetworkPeer peer) : EventArgs
{
    public NetworkPeer Peer { get; } = peer;
}

/// <summary>Raised when a joined peer disconnects or is dropped.</summary>
public sealed class NetworkPeerDisconnectedEventArgs(NetworkPeer peer, NetworkDisconnectReason reason) : EventArgs
{
    public NetworkPeer Peer { get; } = peer;
    public NetworkDisconnectReason Reason { get; } = reason;
}

/// <summary>Raised for every client input command received by the server.</summary>
public sealed class NetworkCommandEventArgs(NetworkPeer peer, int sequence, byte[] payload) : EventArgs
{
    public NetworkPeer Peer { get; } = peer;
    public int Sequence { get; } = sequence;
    public byte[] Payload { get; } = payload;
}
