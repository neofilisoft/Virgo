namespace Virgo.Core.Network;

/// <summary>Logical message kinds exchanged between a Virgo client and server.</summary>
public enum NetworkMessageType : byte
{
    Hello = 1,
    AuthenticationRequest = 2,
    AuthenticationResult = 3,
    JoinAccepted = 4,
    JoinRejected = 5,
    InputCommand = 6,
    Snapshot = 7,
    Ping = 8,
    Pong = 9,
    Disconnect = 10,

    /// <summary>One or more length-prefixed packets batched into a single frame.</summary>
    Batch = 11,

    /// <summary>Remote procedure call: id, sequence and opaque argument blob.</summary>
    RemoteCall = 12,

    /// <summary>Reply to a <see cref="RemoteCall"/>, correlated by sequence.</summary>
    RemoteResponse = 13
}

public enum NetworkDisconnectReason : byte
{
    None = 0,
    ClientRequested = 1,
    ServerShutdown = 2,
    ProtocolViolation = 3,
    Timeout = 4,
    AuthenticationFailed = 5,
    ServerFull = 6
}

/// <summary>Wire header for every frame: 4-byte little-endian payload length followed by the payload.</summary>
public readonly record struct NetworkFrameHeader(NetworkMessageType Type, int PayloadLength)
{
    public const int Size = 5;
    public const int MaxPayloadLength = 256 * 1024;

    public void Write(Span<byte> destination)
    {
        if (destination.Length < Size) throw new ArgumentException("Frame header buffer is too small.", nameof(destination));
        uint total = (uint)(PayloadLength + 1);
        destination[0] = (byte)total;
        destination[1] = (byte)(total >> 8);
        destination[2] = (byte)(total >> 16);
        destination[3] = (byte)(total >> 24);
        destination[4] = (byte)Type;
    }

    public static NetworkMessageType ReadType(ReadOnlySpan<byte> source)
    {
        if (source.Length < Size) throw new InvalidDataException("Frame header is truncated.");
        uint total = (uint)(source[0] | (source[1] << 8) | (source[2] << 16) | (source[3] << 24));
        if (total < 1 || total > MaxPayloadLength + 1u) throw new InvalidDataException($"Frame length {total} is out of range.");
        return (NetworkMessageType)source[4];
    }

    public static int ReadPayloadLength(ReadOnlySpan<byte> source)
    {
        if (source.Length < 4) throw new InvalidDataException("Frame length prefix is truncated.");
        uint total = (uint)(source[0] | (source[1] << 8) | (source[2] << 16) | (source[3] << 24));
        if (total < 1 || total > MaxPayloadLength + 1u) throw new InvalidDataException($"Frame length {total} is out of range.");
        return (int)total - 1;
    }
}

/// <summary>Raised when a peer sends data that cannot be decoded; the connection should be dropped.</summary>
public sealed class NetworkProtocolException : Exception
{
    public NetworkProtocolException(string message) : base(message) { }
    public NetworkProtocolException(string message, Exception inner) : base(message, inner) { }
}
