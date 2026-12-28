using System.Buffers.Binary;
using System.Text;

namespace Virgo.Core.Network;

/// <summary>Small helpers for encoding nested payloads inside a frame.</summary>
public static class NetworkPayload
{
    public static void WriteString(BinaryWriter writer, string? value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
        if (bytes.Length > ushort.MaxValue) throw new ArgumentException("String payload is too large.", nameof(value));
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }

    public static string ReadString(BinaryReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ushort length = reader.ReadUInt16();
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new NetworkProtocolException("String payload is truncated.");
        return Encoding.UTF8.GetString(bytes);
    }

    public static void WriteBytes(BinaryWriter writer, ReadOnlySpan<byte> value)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write(value.Length);
        writer.Write(value);
    }

    public static byte[] ReadBytes(BinaryReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        int length = reader.ReadInt32();
        if (length < 0 || length > NetworkFrameHeader.MaxPayloadLength)
            throw new NetworkProtocolException($"Blob length {length} is out of range.");
        var bytes = reader.ReadBytes(length);
        if (bytes.Length != length) throw new NetworkProtocolException("Blob payload is truncated.");
        return bytes;
    }

    /// <summary>Wraps a payload with its frame header into one contiguous buffer.</summary>
    public static byte[] Frame(NetworkMessageType type, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > NetworkFrameHeader.MaxPayloadLength)
            throw new ArgumentOutOfRangeException(nameof(payload), "Payload exceeds the maximum frame size.");
        var buffer = new byte[NetworkFrameHeader.Size + payload.Length];
        new NetworkFrameHeader(type, payload.Length).Write(buffer);
        payload.CopyTo(buffer.AsSpan(NetworkFrameHeader.Size));
        return buffer;
    }

    /// <summary>Builds a payload from a writer callback and frames it.</summary>
    public static byte[] Frame(NetworkMessageType type, Action<BinaryWriter> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        using var stream = new MemoryStream(256);
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            write(writer);
        return Frame(type, stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    /// <summary>Decodes a frame payload into a fresh reader. The caller owns the returned stream.</summary>
    public static BinaryReader OpenReader(ReadOnlySpan<byte> payload)
    {
        var copy = payload.ToArray();
        return new BinaryReader(new MemoryStream(copy, writable: false), Encoding.UTF8);
    }

    public static float ReadHalfPrecision(BinaryReader reader) => reader.ReadSingle();

    public static void WriteVector3(BinaryWriter writer, Microsoft.Xna.Framework.Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }

    public static Microsoft.Xna.Framework.Vector3 ReadVector3(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    public static uint ComputeChecksum(ReadOnlySpan<byte> data)
    {
        uint hash = 2166136261u;
        foreach (byte value in data)
        {
            hash ^= value;
            hash *= 16777619u;
        }
        return hash;
    }

    public static void WriteUInt32LittleEndian(Span<byte> destination, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(destination, value);
}
