namespace Virgo.Core.Network;

/// <summary>
/// Data-oriented packet stream: packets are packed back to back in one buffer with a
/// length prefix each, so a whole tick costs one allocation and one socket write.
/// </summary>
public sealed class PacketWriter
{
    private byte[] _buffer;
    private int _length;
    private bool _sealed;

    public PacketWriter(int capacity = 512)
    {
        if (capacity < NetworkFrameHeader.Size) throw new ArgumentOutOfRangeException(nameof(capacity));
        _buffer = new byte[capacity];
    }

    public int Length => _length;
    public int PacketCount { get; private set; }
    public bool IsEmpty => PacketCount == 0;

    /// <summary>Reserves space for one packet and returns the span to fill. Call <see cref="EndPacket"/> when done.</summary>
    public Span<byte> BeginPacket(NetworkMessageType type)
    {
        if (_sealed) throw new InvalidOperationException("The packet writer is sealed.");
        EnsureCapacity(NetworkFrameHeader.Size);
        int headerOffset = _length;
        _length += NetworkFrameHeader.Size;
        PendingPacket = new PendingState(headerOffset, type);
        return _buffer.AsSpan(_length);
    }

    /// <summary>Adds a complete packet from an existing payload.</summary>
    public void WritePacket(NetworkMessageType type, ReadOnlySpan<byte> payload)
    {
        if (_sealed) throw new InvalidOperationException("The packet writer is sealed.");
        int needed = NetworkFrameHeader.Size + payload.Length;
        EnsureCapacity(needed);
        new NetworkFrameHeader(type, payload.Length).Write(_buffer.AsSpan(_length));
        payload.CopyTo(_buffer.AsSpan(_length + NetworkFrameHeader.Size));
        _length += needed;
        PacketCount++;
    }

    /// <summary>Closes the packet opened by <see cref="BeginPacket"/> using the bytes actually written.</summary>
    public void EndPacket(int bytesWritten)
    {
        if (PendingPacket is not PendingState pending)
            throw new InvalidOperationException("No packet is open.");
        if (bytesWritten < 0) throw new ArgumentOutOfRangeException(nameof(bytesWritten));

        _length = pending.HeaderOffset + NetworkFrameHeader.Size + bytesWritten;
        new NetworkFrameHeader(pending.Type, bytesWritten).Write(_buffer.AsSpan(pending.HeaderOffset));
        _length = pending.HeaderOffset + NetworkFrameHeader.Size + bytesWritten;
        PendingPacket = null;
        PacketCount++;
    }

    /// <summary>Marks the stream complete and returns the contiguous packet bytes.</summary>
    public ReadOnlySpan<byte> Seal()
    {
        _sealed = true;
        return _buffer.AsSpan(0, _length);
    }

    public byte[] ToArray() => _sealed ? _buffer.AsSpan(0, _length).ToArray() : throw new InvalidOperationException("Seal before copying.");

    /// <summary>Frames the sealed packet stream for the transport.</summary>
    public byte[] ToFrame() => NetworkPayload.Frame(NetworkMessageType.Batch, Seal());

    public void Reset()
    {
        _length = 0;
        PacketCount = 0;
        _sealed = false;
        PendingPacket = null;
    }

    private PendingState? PendingPacket { get; set; }

    private void EnsureCapacity(int additional)
    {
        int required = _length + additional;
        if (required <= _buffer.Length) return;
        int size = Math.Max(_buffer.Length * 2, required);
        Array.Resize(ref _buffer, size);
    }

    private readonly record struct PendingState(int HeaderOffset, NetworkMessageType Type);
}

/// <summary>Zero-copy reader over a packet stream produced by <see cref="PacketWriter"/>.</summary>
public ref struct PacketReader
{
    private readonly ReadOnlySpan<byte> _buffer;
    private int _offset;

    public PacketReader(ReadOnlySpan<byte> buffer)
    {
        _buffer = buffer;
        _offset = 0;
        Count = 0;
    }

    public int Count { get; private set; }
    public bool IsComplete => _offset >= _buffer.Length;

    public NetworkMessageType Type { get; private set; }
    public ReadOnlySpan<byte> Payload { get; private set; }

    /// <summary>Advances to the next packet. Returns false at the end of the stream.</summary>
    public bool TryReadNext()
    {
        if (_offset + NetworkFrameHeader.Size > _buffer.Length) return false;

        var header = _buffer.Slice(_offset, NetworkFrameHeader.Size);
        int payloadLength;
        try
        {
            payloadLength = NetworkFrameHeader.ReadPayloadLength(header);
            Type = NetworkFrameHeader.ReadType(header);
        }
        catch (InvalidDataException exception)
        {
            throw new NetworkProtocolException(exception.Message, exception);
        }

        int start = _offset + NetworkFrameHeader.Size;
        if (start + payloadLength > _buffer.Length)
            throw new NetworkProtocolException("Packet payload runs past the end of the stream.");

        Payload = _buffer.Slice(start, payloadLength);
        _offset = start + payloadLength;
        Count++;
        return true;
    }
}
