using System.Security.Cryptography;
using System.Text.Json;

namespace Virgo.Core.Assets;

public sealed record AssetDependency(string RelativePath, long Size, string Sha256);

public sealed record AssetRecord(string Id, string RelativePath, AssetKind Kind, long Size, string Sha256)
{
    public AssetDependency[] Dependencies { get; init; } = [];
}

public sealed class AssetRegistry(string projectRoot, string assetDirectory = "Assets")
{
    private readonly string _root = NormalizeRoot(projectRoot);
    private readonly string _assetRoot = ResolveAssetRoot(NormalizeRoot(projectRoot), assetDirectory);
    private readonly Dictionary<string, AssetRecord> _records = new(StringComparer.OrdinalIgnoreCase);
    private string ManifestPath => Path.Combine(_root, ".virgo", "assets.json");
    public IReadOnlyCollection<AssetRecord> Records => _records.Values;

    public AssetRecord Import(string sourcePath, string? assetId = null)
    {
        var kind = AssetLoader.Classify(sourcePath);
        if (kind == AssetKind.Unknown) throw new NotSupportedException($"Unsupported asset: {Path.GetExtension(sourcePath)}");
        var source = Path.GetFullPath(sourcePath);
        var importRoot = _assetRoot; Directory.CreateDirectory(importRoot);
        if (!File.Exists(source)) throw new FileNotFoundException("Asset source was not found.", source);
        var fileName = Path.GetFileName(source);
        string target;
        string[] dependencies;
        if (kind == AssetKind.Gltf)
        {
            target = Path.Combine(importRoot, "Imported", $"{Path.GetFileNameWithoutExtension(source)}-{Guid.NewGuid():N}", fileName);
            dependencies = CopyGltfAndDependencies(source, target);
        }
        else
        {
            target = Path.Combine(importRoot, fileName);
            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase) || File.Exists(target))
                target = Path.Combine(importRoot, $"{Path.GetFileNameWithoutExtension(source)}-{Guid.NewGuid():N}{Path.GetExtension(source)}");
            File.Copy(source, target, false);
            dependencies = [];
        }
        using var stream = File.OpenRead(target);
        var record = new AssetRecord(assetId ?? Path.GetFileNameWithoutExtension(target), ToProjectRelative(target), kind, stream.Length, Convert.ToHexString(SHA256.HashData(stream)))
        {
            Dependencies = dependencies.Select(path => HashDependency(path)).ToArray()
        };
        _records[record.Id] = record;
        return record;
    }

    public string Resolve(AssetRecord record)
    {
        return ResolveRelative(record.RelativePath);
    }

    public string Resolve(AssetDependency dependency) => ResolveRelative(dependency.RelativePath);

    public bool TryGet(string id, out AssetRecord record) => _records.TryGetValue(id, out record!);

    private static string ResolveAssetRoot(string root, string assetDirectory)
    {
        if (string.IsNullOrWhiteSpace(assetDirectory) || Path.IsPathRooted(assetDirectory))
            throw new InvalidDataException("Asset directory must be a project-relative path.");
        var full = Path.GetFullPath(Path.Combine(root, assetDirectory));
        if (!full.StartsWith(GetRootPrefix(root), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Asset directory must remain inside the project.");
        return full;
    }

    private static string NormalizeRoot(string root) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    private static string GetRootPrefix(string root) => Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;

    private AssetDependency HashDependency(string path)
    {
        using var stream = File.OpenRead(path);
        return new AssetDependency(ToProjectRelative(path), stream.Length, Convert.ToHexString(SHA256.HashData(stream)));
    }

    private string ToProjectRelative(string path) => Path.GetRelativePath(_root, path).Replace(Path.DirectorySeparatorChar, '/');

    private string ResolveRelative(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)) throw new InvalidDataException("Asset paths must be project-relative.");
        var path = Path.GetFullPath(Path.Combine(_root, relativePath));
        if (!path.StartsWith(GetRootPrefix(_root), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Asset path escapes project root.");
        return path;
    }

    private static string[] CopyGltfAndDependencies(string source, string target)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(source));
        var sourceRoot = Path.GetDirectoryName(Path.GetFullPath(source))!;
        var targetRoot = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(targetRoot);
        File.Copy(source, target, false);

        var copied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in new[] { "buffers", "images" })
        {
            if (!document.RootElement.TryGetProperty(section, out var entries)) continue;
            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("uri", out var uriProperty)) continue;
                var uri = uriProperty.GetString();
                if (string.IsNullOrWhiteSpace(uri) || uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                if (Uri.TryCreate(uri, UriKind.Absolute, out _)) throw new InvalidDataException("glTF import only accepts project-relative external dependencies.");
                var relative = Uri.UnescapeDataString(uri.Replace('/', Path.DirectorySeparatorChar));
                var dependencySource = Path.GetFullPath(Path.Combine(sourceRoot, relative));
                if (!dependencySource.StartsWith(sourceRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("glTF dependency escapes its source directory.");
                if (!File.Exists(dependencySource)) throw new FileNotFoundException("glTF external dependency was not found.", dependencySource);
                var dependencyTarget = Path.GetFullPath(Path.Combine(targetRoot, relative));
                if (!dependencyTarget.StartsWith(targetRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("glTF dependency escapes its import directory.");
                Directory.CreateDirectory(Path.GetDirectoryName(dependencyTarget)!);
                if (copied.Add(dependencyTarget)) File.Copy(dependencySource, dependencyTarget, false);
            }
        }
        return copied.ToArray();
    }

    public void SaveManifest()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);
        var temp = ManifestPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_records.Values.OrderBy(x => x.Id), new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, ManifestPath, true);
    }

    public void LoadManifest(bool verifyContent = true)
    {
        if (!File.Exists(ManifestPath)) return;
        var records = JsonSerializer.Deserialize<AssetRecord[]>(File.ReadAllText(ManifestPath)) ?? [];
        var next = new Dictionary<string, AssetRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in records)
        {
            var path = Resolve(record);
            if (!File.Exists(path)) throw new FileNotFoundException($"Registered asset '{record.Id}' is missing.", path);
            if (verifyContent)
            {
                using var stream = File.OpenRead(path);
                if (stream.Length != record.Size || !Convert.ToHexString(SHA256.HashData(stream)).Equals(record.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Registered asset '{record.Id}' changed. Reimport it.");
                foreach (var dependency in record.Dependencies ?? [])
                {
                    var dependencyPath = Resolve(dependency);
                    if (!File.Exists(dependencyPath)) throw new FileNotFoundException($"Dependency of asset '{record.Id}' is missing.", dependencyPath);
                    using var dependencyStream = File.OpenRead(dependencyPath);
                    if (dependencyStream.Length != dependency.Size || !Convert.ToHexString(SHA256.HashData(dependencyStream)).Equals(dependency.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"Dependency of asset '{record.Id}' changed. Reimport the asset.");
                }
            }
            next.Add(record.Id, record);
        }
        _records.Clear(); foreach (var pair in next) _records.Add(pair.Key, pair.Value);
    }
}
