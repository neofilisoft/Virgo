using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Virgo.Core.Assets;

public sealed record ResourceArchiveEntry(string RelativePath, long Offset, int Length, string Sha256);

/// <summary>Packs and reads SHA-256 verified, obfuscated binary resource bundles (.pak) for Data/Resource.</summary>
public sealed class ResourceArchive : IDisposable
{
    private static readonly byte[] Magic = "VGPK"u8.ToArray();
    private const int CurrentVersion = 1;

    private readonly FileStream _stream;
    private readonly byte[] _key;
    private readonly Dictionary<string, ResourceArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public IReadOnlyDictionary<string, ResourceArchiveEntry> Entries => _entries;

    private ResourceArchive(FileStream stream, byte[] key, IEnumerable<ResourceArchiveEntry> entries)
    {
        _stream = stream;
        _key = key;
        foreach (var e in entries)
            _entries[e.RelativePath] = e;
    }

    public static IReadOnlyList<ResourceArchiveEntry> PackDirectory(string sourceDirectory, string outputPakPath, string? passphrase = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPakPath);
        var srcRoot = Path.GetFullPath(sourceDirectory);
        if (!Directory.Exists(srcRoot))
            throw new DirectoryNotFoundException($"Source asset directory not found: {srcRoot}");

        var key = DeriveKey(passphrase ?? "VirgoResourceKey");
        var files = Directory.EnumerateFiles(srcRoot, "*.*", SearchOption.AllDirectories)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var fullOut = Path.GetFullPath(outputPakPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOut)!);
        var tempOut = $"{fullOut}.{Guid.NewGuid():N}.tmp";

        var entries = new List<ResourceArchiveEntry>(files.Length);
        using (var fs = new FileStream(tempOut, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(Magic);
            Span<byte> header = stackalloc byte[12];
            BinaryPrimitives.WriteInt32LittleEndian(header[..4], CurrentVersion);
            BinaryPrimitives.WriteInt32LittleEndian(header[4..8], files.Length);
            BinaryPrimitives.WriteInt32LittleEndian(header[8..12], 0);
            fs.Write(header);

            foreach (var file in files)
            {
                string rel = Path.GetRelativePath(srcRoot, file).Replace('\\', '/');
                byte[] plain = File.ReadAllBytes(file);
                string sha = Convert.ToHexString(SHA256.HashData(plain));
                byte[] cipher = TransformXor(plain, key, rel);
                long offset = fs.Position;
                fs.Write(cipher, 0, cipher.Length);
                entries.Add(new ResourceArchiveEntry(rel, offset, cipher.Length, sha));
            }

            long indexOffset = fs.Position;
            using var bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: true);
            foreach (var entry in entries)
            {
                byte[] pathBytes = Encoding.UTF8.GetBytes(entry.RelativePath);
                bw.Write(pathBytes.Length);
                bw.Write(pathBytes);
                bw.Write(entry.Offset);
                bw.Write(entry.Length);
                byte[] shaBytes = Encoding.ASCII.GetBytes(entry.Sha256);
                bw.Write(shaBytes.Length);
                bw.Write(shaBytes);
            }
            bw.Flush();

            fs.Position = 12;
            Span<byte> tocOffsetBytes = stackalloc byte[8];
            // Store indexOffset in last 4 bytes if <4GB (or extend header in v2); write 32-bit offset at byte 12
            BinaryPrimitives.WriteInt32LittleEndian(tocOffsetBytes[..4], checked((int)indexOffset));
            fs.Write(tocOffsetBytes[..4]);
        }

        File.Move(tempOut, fullOut, overwrite: true);
        return entries;
    }

    public static ResourceArchive Open(string pakPath, string? passphrase = null)
    {
        var fullPath = Path.GetFullPath(pakPath);
        var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            Span<byte> header = stackalloc byte[16];
            if (fs.Read(header) != 16 || !header[..4].SequenceEqual(Magic))
                throw new InvalidDataException("Invalid Virgo resource archive header.");

            int version = BinaryPrimitives.ReadInt32LittleEndian(header[4..8]);
            if (version != CurrentVersion)
                throw new InvalidDataException($"Unsupported resource archive version {version}.");

            int count = BinaryPrimitives.ReadInt32LittleEndian(header[8..12]);
            int indexOffset = BinaryPrimitives.ReadInt32LittleEndian(header[12..16]);
            fs.Position = indexOffset;

            var entries = new List<ResourceArchiveEntry>(count);
            using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
            for (int i = 0; i < count; i++)
            {
                int pathLen = br.ReadInt32();
                string rel = Encoding.UTF8.GetString(br.ReadBytes(pathLen));
                long offset = br.ReadInt64();
                int length = br.ReadInt32();
                int shaLen = br.ReadInt32();
                string sha = Encoding.ASCII.GetString(br.ReadBytes(shaLen));
                entries.Add(new ResourceArchiveEntry(rel, offset, length, sha));
            }

            return new ResourceArchive(fs, DeriveKey(passphrase ?? "VirgoResourceKey"), entries);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    public byte[] ReadBytes(string relativePath, bool verifySha256 = true)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ResourceArchive));
        string normalized = relativePath.Replace('\\', '/');
        if (!_entries.TryGetValue(normalized, out var entry))
            throw new KeyNotFoundException($"Resource '{normalized}' not found in archive.");

        byte[] cipher = new byte[entry.Length];
        lock (_stream)
        {
            _stream.Position = entry.Offset;
            _stream.ReadExactly(cipher);
        }

        byte[] plain = TransformXor(cipher, _key, entry.RelativePath);
        if (verifySha256)
        {
            string actual = Convert.ToHexString(SHA256.HashData(plain));
            if (!string.Equals(actual, entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Resource '{normalized}' failed SHA-256 integrity check.");
        }
        return plain;
    }

    public int VerifyAllEntries()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ResourceArchive));
        int count = 0;
        foreach (var path in _entries.Keys)
        {
            _ = ReadBytes(path, verifySha256: true);
            count++;
        }
        return count;
    }

    private static byte[] DeriveKey(string passphrase) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(passphrase));

    private static byte[] TransformXor(byte[] data, byte[] key, string salt)
    {
        byte[] saltHash = SHA256.HashData(Encoding.UTF8.GetBytes(salt));
        byte[] output = new byte[data.Length];
        for (int i = 0; i < data.Length; i++)
            output[i] = (byte)(data[i] ^ key[i % key.Length] ^ saltHash[i % saltHash.Length]);
        return output;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stream.Dispose();
    }
}
