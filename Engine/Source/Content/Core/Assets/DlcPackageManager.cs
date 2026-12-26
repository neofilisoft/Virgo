using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Virgo.Core.Assets;

public sealed record DlcManifest(
    string Id,
    string Name,
    string Version = "1.0.0",
    string MinEngineVersion = "1.0.0",
    int Priority = 100,
    string MountPoint = "",
    string? ContentSha256 = null,
    IReadOnlyList<string>? RequiredEntries = null);

public sealed record DlcMountInfo(
    DlcManifest Manifest,
    string PakPath,
    int EntryCount,
    bool IntegrityVerified,
    DateTimeOffset MountedAtUtc);

/// <summary>
/// Unity Addressables / Unreal Engine-style layered .pak (VGPK) DLC mounting system.
/// Reads dlc_manifest.json inside each .pak, verifies entry SHA-256 hashes, and resolves assets by descending priority.
/// </summary>
public sealed class DlcMountManager : IDisposable
{
    public const string ManifestEntryName = "dlc_manifest.json";
    public static readonly Version EngineVersion = new(1, 1, 0);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private sealed class MountedPackage(DlcMountInfo info, ResourceArchive archive, string normalizedMountPoint)
    {
        public DlcMountInfo Info { get; } = info;
        public ResourceArchive Archive { get; } = archive;
        public string NormalizedMountPoint { get; } = normalizedMountPoint;
    }

    private readonly List<MountedPackage> _packages = [];
    private ResourceArchive? _baseArchive;
    private bool _disposed;

    public IReadOnlyList<DlcMountInfo> MountedDlcs =>
        _packages.OrderByDescending(p => p.Info.Manifest.Priority)
                 .ThenBy(p => p.Info.Manifest.Id, StringComparer.OrdinalIgnoreCase)
                 .Select(p => p.Info)
                 .ToArray();

    public void MountBaseArchive(string basePakPath, string? passphrase = null)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(basePakPath);
        _baseArchive?.Dispose();
        _baseArchive = ResourceArchive.Open(basePakPath, passphrase);
    }

    public DlcMountInfo MountDlcPak(
        string pakPath,
        string? passphrase = null,
        bool verifyAllEntries = true,
        bool requireManifest = true)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(pakPath);

        string fullPath = Path.GetFullPath(pakPath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("DLC .pak archive not found.", fullPath);

        var archive = ResourceArchive.Open(fullPath, passphrase);
        try
        {
            DlcManifest manifest;
            if (archive.Entries.ContainsKey(ManifestEntryName))
            {
                string json = Encoding.UTF8.GetString(archive.ReadBytes(ManifestEntryName, verifySha256: true));
                manifest = JsonSerializer.Deserialize<DlcManifest>(json, JsonOptions)
                    ?? throw new InvalidDataException($"Invalid {ManifestEntryName} in DLC '{fullPath}'.");
            }
            else if (!requireManifest)
            {
                string fallbackId = Path.GetFileNameWithoutExtension(fullPath);
                manifest = new DlcManifest(fallbackId, fallbackId);
            }
            else
            {
                throw new InvalidDataException($"DLC archive '{fullPath}' does not contain '{ManifestEntryName}'.");
            }

            ValidateManifest(manifest, archive);

            int verifiedCount = archive.Entries.Count;
            if (verifyAllEntries)
                verifiedCount = archive.VerifyAllEntries();

            if (!string.IsNullOrWhiteSpace(manifest.ContentSha256))
            {
                string actualDigest = ComputeArchiveContentDigest(archive);
                if (!string.Equals(actualDigest, manifest.ContentSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"DLC '{manifest.Id}' failed ContentSha256 verification.");
            }

            UnmountDlc(manifest.Id);
            string mountPoint = NormalizeMountPoint(manifest.MountPoint);
            var info = new DlcMountInfo(manifest, fullPath, verifiedCount, verifyAllEntries, DateTimeOffset.UtcNow);
            _packages.Add(new MountedPackage(info, archive, mountPoint));
            return info;
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    public IReadOnlyList<DlcMountInfo> MountDirectory(
        string dlcDirectory,
        string? passphrase = null,
        bool verifyAllEntries = true,
        bool requireManifest = true)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(dlcDirectory);
        if (!Directory.Exists(dlcDirectory))
            return [];

        var mounted = new List<DlcMountInfo>();
        var files = Directory.EnumerateFiles(dlcDirectory, "*.*", SearchOption.TopDirectoryOnly)
            .Where(static p =>
                p.EndsWith(".pak", StringComparison.OrdinalIgnoreCase) ||
                p.EndsWith(".vgpk", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
            mounted.Add(MountDlcPak(file, passphrase, verifyAllEntries, requireManifest));

        return mounted;
    }

    public bool UnmountDlc(string dlcId)
    {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(dlcId)) return false;

        for (int i = _packages.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_packages[i].Info.Manifest.Id, dlcId, StringComparison.OrdinalIgnoreCase))
            {
                _packages[i].Archive.Dispose();
                _packages.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    public bool IsDlcMounted(string dlcId) =>
        _packages.Any(p => string.Equals(p.Info.Manifest.Id, dlcId, StringComparison.OrdinalIgnoreCase));

    public bool ContainsEntry(string virtualPath)
    {
        ThrowIfDisposed();
        string norm = virtualPath.Replace('\\', '/').TrimStart('/');
        foreach (var pkg in _packages.OrderByDescending(p => p.Info.Manifest.Priority))
        {
            if (TryMapToArchivePath(pkg, norm, out _))
                return true;
        }
        return _baseArchive is not null && _baseArchive.Entries.ContainsKey(norm);
    }

    public bool TryReadBytes(string virtualPath, out byte[] data, bool verifySha256 = true)
    {
        ThrowIfDisposed();
        string norm = virtualPath.Replace('\\', '/').TrimStart('/');
        foreach (var pkg in _packages.OrderByDescending(p => p.Info.Manifest.Priority))
        {
            if (TryMapToArchivePath(pkg, norm, out var relPath))
            {
                data = pkg.Archive.ReadBytes(relPath, verifySha256);
                return true;
            }
        }

        if (_baseArchive is not null && _baseArchive.Entries.ContainsKey(norm))
        {
            data = _baseArchive.ReadBytes(norm, verifySha256);
            return true;
        }

        data = [];
        return false;
    }

    public IReadOnlyList<string> ListEntries(string? prefix = null)
    {
        ThrowIfDisposed();
        string normPrefix = (prefix ?? string.Empty).Replace('\\', '/').TrimStart('/');
        var result = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_baseArchive is not null)
        {
            foreach (var key in _baseArchive.Entries.Keys)
            {
                if (string.IsNullOrEmpty(normPrefix) || key.StartsWith(normPrefix, StringComparison.OrdinalIgnoreCase))
                    result.Add(key);
            }
        }

        foreach (var pkg in _packages)
        {
            foreach (var key in pkg.Archive.Entries.Keys)
            {
                if (string.Equals(key, ManifestEntryName, StringComparison.OrdinalIgnoreCase))
                    continue;
                string vPath = string.IsNullOrEmpty(pkg.NormalizedMountPoint)
                    ? key
                    : $"{pkg.NormalizedMountPoint}/{key}";
                if (string.IsNullOrEmpty(normPrefix) || vPath.StartsWith(normPrefix, StringComparison.OrdinalIgnoreCase))
                    result.Add(vPath);
            }
        }

        return [.. result];
    }

    public static string ComputeArchiveContentDigest(ResourceArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        var sb = new StringBuilder();
        foreach (var kv in archive.Entries.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(kv.Key, ManifestEntryName, StringComparison.OrdinalIgnoreCase))
                continue;
            sb.Append(kv.Value.RelativePath).Append(':').Append(kv.Value.Sha256).Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static void ValidateManifest(DlcManifest manifest, ResourceArchive archive)
    {
        if (string.IsNullOrWhiteSpace(manifest.Id))
            throw new InvalidDataException("DLC manifest is missing required 'Id'.");

        if (Version.TryParse(manifest.MinEngineVersion, out var minVer) && EngineVersion < minVer)
            throw new InvalidOperationException($"DLC '{manifest.Id}' requires Virgo Engine {minVer}, current is {EngineVersion}.");

        if (manifest.RequiredEntries is not null)
        {
            foreach (var req in manifest.RequiredEntries)
            {
                string norm = req.Replace('\\', '/').TrimStart('/');
                if (!archive.Entries.ContainsKey(norm))
                    throw new InvalidDataException($"DLC '{manifest.Id}' is missing required entry '{norm}'.");
            }
        }
    }

    private static bool TryMapToArchivePath(MountedPackage pkg, string virtualPath, out string archiveRelativePath)
    {
        if (string.IsNullOrEmpty(pkg.NormalizedMountPoint))
        {
            if (pkg.Archive.Entries.ContainsKey(virtualPath))
            {
                archiveRelativePath = virtualPath;
                return true;
            }
        }
        else if (virtualPath.StartsWith(pkg.NormalizedMountPoint + "/", StringComparison.OrdinalIgnoreCase))
        {
            string candidate = virtualPath[(pkg.NormalizedMountPoint.Length + 1)..];
            if (pkg.Archive.Entries.ContainsKey(candidate))
            {
                archiveRelativePath = candidate;
                return true;
            }
        }

        archiveRelativePath = string.Empty;
        return false;
    }

    private static string NormalizeMountPoint(string? mountPoint) =>
        (mountPoint ?? string.Empty).Replace('\\', '/').Trim('/');

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _baseArchive?.Dispose();
        _baseArchive = null;
        foreach (var pkg in _packages)
            pkg.Archive.Dispose();
        _packages.Clear();
    }
}
