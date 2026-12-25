using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Virgo.Core.State;

public sealed record SaveMetadata(
    int FormatVersion,
    string SlotName,
    DateTimeOffset SavedAtUtc,
    double PlayTimeSeconds,
    string PayloadSha256);

public sealed record SaveEnvelope<T>(SaveMetadata Metadata, T Payload);

public sealed record SaveStorageOptions(
    string FileExtension = ".sav",
    bool IncludeFields = true);

/// <summary>Atomic, integrity-checked portable save slot storage (e.g. Save0.sav, Save1.sav).</summary>
public sealed class SaveStorage
{
    public const int CurrentFormatVersion = 1;
    private readonly SaveStorageOptions _options;
    private readonly JsonSerializerOptions _jsonOptions;

    public string RootDirectory { get; }
    public string FileExtension { get; }

    public SaveStorage(string rootDirectory, SaveStorageOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _options = options ?? new SaveStorageOptions();
        FileExtension = NormalizeExtension(_options.FileExtension);
        _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            IncludeFields = _options.IncludeFields
        };
        RootDirectory = Path.GetFullPath(rootDirectory);
        Directory.CreateDirectory(RootDirectory);
    }

    public string GetSlotFilePath(string slotName) => ResolveSlotPath(slotName);

    public SaveMetadata SaveSlot<T>(string slotName, T payload, double playTimeSeconds = 0)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var path = ResolveSlotPath(slotName);
        var payloadJson = JsonSerializer.Serialize(payload, _jsonOptions);
        var hash = ComputeSha256(payloadJson);
        var metadata = new SaveMetadata(CurrentFormatVersion, slotName, DateTimeOffset.UtcNow, Math.Max(0, playTimeSeconds), hash);
        var envelope = new SaveEnvelope<T>(metadata, payload);
        var envelopeJson = JsonSerializer.Serialize(envelope, _jsonOptions);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, envelopeJson, Encoding.UTF8);
        File.Move(tempPath, path, overwrite: true);
        return metadata;
    }

    public SaveEnvelope<T> LoadSlot<T>(string slotName, bool verifyChecksum = true)
    {
        var path = ResolveSlotPath(slotName);
        if (!File.Exists(path))
        {
            var legacyPath = Path.Combine(RootDirectory, $"{slotName}.save.json");
            if (File.Exists(legacyPath))
                path = legacyPath;
            else
                throw new FileNotFoundException($"Save slot '{slotName}' does not exist.", path);
        }

        var envelope = JsonSerializer.Deserialize<SaveEnvelope<T>>(File.ReadAllText(path, Encoding.UTF8), _jsonOptions)
            ?? throw new InvalidDataException($"Save slot '{slotName}' is empty or corrupt.");

        if (envelope.Metadata.FormatVersion != CurrentFormatVersion)
            throw new InvalidDataException($"Unsupported save format version {envelope.Metadata.FormatVersion}.");

        if (verifyChecksum)
        {
            var payloadJson = JsonSerializer.Serialize(envelope.Payload, _jsonOptions);
            var actualHash = ComputeSha256(payloadJson);
            if (!string.Equals(actualHash, envelope.Metadata.PayloadSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Save slot '{slotName}' failed SHA-256 integrity verification.");
        }

        return envelope;
    }

    public bool TryLoadSlot<T>(string slotName, out SaveEnvelope<T>? envelope, bool verifyChecksum = true)
    {
        try
        {
            envelope = LoadSlot<T>(slotName, verifyChecksum);
            return true;
        }
        catch
        {
            envelope = null;
            return false;
        }
    }

    public IReadOnlyList<string> ListSlots()
    {
        if (!Directory.Exists(RootDirectory)) return [];
        var primary = Directory.EnumerateFiles(RootDirectory, $"*{FileExtension}", SearchOption.TopDirectoryOnly)
            .Select(p => Path.GetFileName(p)[..^FileExtension.Length]);
        var legacy = !string.Equals(FileExtension, ".save.json", StringComparison.OrdinalIgnoreCase)
            ? Directory.EnumerateFiles(RootDirectory, "*.save.json", SearchOption.TopDirectoryOnly)
                .Select(p => Path.GetFileName(p)[..^".save.json".Length])
            : Enumerable.Empty<string>();

        return primary.Concat(legacy)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public bool DeleteSlot(string slotName)
    {
        bool deleted = false;
        var path = ResolveSlotPath(slotName);
        if (File.Exists(path))
        {
            File.Delete(path);
            deleted = true;
        }
        var legacyPath = Path.Combine(RootDirectory, $"{slotName}.save.json");
        if (File.Exists(legacyPath))
        {
            File.Delete(legacyPath);
            deleted = true;
        }
        return deleted;
    }

    private string ResolveSlotPath(string slotName)
    {
        if (string.IsNullOrWhiteSpace(slotName) ||
            slotName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            slotName.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid save slot name.", nameof(slotName));
        }
        return Path.Combine(RootDirectory, $"{slotName}{FileExtension}");
    }

    private static string NormalizeExtension(string ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return ".sav";
        ext = ext.Trim();
        return ext.StartsWith('.') ? ext : "." + ext;
    }

    private static string ComputeSha256(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes);
    }
}
