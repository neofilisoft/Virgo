using System.Buffers.Binary;
using System.Text;
using Microsoft.Xna.Framework;

namespace Virgo.Core.Network;

/// <summary>One replicated entity pose inside a snapshot.</summary>
public readonly record struct NetworkSnapshotEntity(int EntityId, Vector3 Position, Vector3 Velocity);

/// <summary>Authoritative world state for a single tick, serialized with an integrity checksum.</summary>
public sealed record NetworkSnapshot(long Tick, IReadOnlyList<NetworkSnapshotEntity> Entities)
{
    public const int MaxEntities = 65535;
    public const int BytesPerEntity = 28;
    private const int ChecksumSize = 4;

    /// <summary>Serializes the snapshot into a payload (tick, count, entities, FNV-1a checksum).</summary>
    public byte[] ToPayload()
    {
        if (Entities.Count > MaxEntities)
            throw new InvalidOperationException($"Snapshot contains {Entities.Count} entities, the limit is {MaxEntities}.");

        using var stream = new MemoryStream(16 + Entities.Count * BytesPerEntity + ChecksumSize);
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Tick);
            writer.Write((ushort)Entities.Count);
            foreach (var entity in Entities)
            {
                writer.Write(entity.EntityId);
                NetworkPayload.WriteVector3(writer, entity.Position);
                NetworkPayload.WriteVector3(writer, entity.Velocity);
            }
        }

        var body = stream.GetBuffer().AsSpan(0, (int)stream.Length).ToArray();
        var payload = new byte[body.Length + ChecksumSize];
        body.CopyTo(payload, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(body.Length), NetworkPayload.ComputeChecksum(body));
        return payload;
    }

    /// <summary>Parses a payload produced by <see cref="ToPayload"/>, verifying the checksum.</summary>
    public static NetworkSnapshot FromPayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 8 + ChecksumSize)
            throw new NetworkProtocolException($"Snapshot payload of {payload.Length} bytes is truncated.");

        int bodyLength = payload.Length - ChecksumSize;
        uint expected = BinaryPrimitives.ReadUInt32LittleEndian(payload[bodyLength..]);
        uint actual = NetworkPayload.ComputeChecksum(payload[..bodyLength]);
        if (expected != actual)
            throw new NetworkProtocolException($"Snapshot checksum mismatch (expected 0x{expected:X8}, got 0x{actual:X8}).");

        using var reader = NetworkPayload.OpenReader(payload[..bodyLength]);
        long tick = reader.ReadInt64();
        ushort count = reader.ReadUInt16();
        var entities = new NetworkSnapshotEntity[count];
        for (int i = 0; i < count; i++)
        {
            int entityId = reader.ReadInt32();
            Vector3 position = NetworkPayload.ReadVector3(reader);
            Vector3 velocity = NetworkPayload.ReadVector3(reader);
            entities[i] = new NetworkSnapshotEntity(entityId, position, velocity);
        }

        return new NetworkSnapshot(tick, entities);
    }

    public static NetworkSnapshot Empty(long tick) => new(tick, []);
}
