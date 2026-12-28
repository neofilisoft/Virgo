namespace Virgo.Core.Graphics;

/// <summary>Identifies the compiled container of an HLSL shader artifact.</summary>
public enum ShaderBytecodeFormat
{
    Unknown,
    Dxbc,
    Dxil,
    SpirV
}

/// <summary>One compiled shader stage that can be handed to a Direct3D or Vulkan backend.</summary>
public sealed record ShaderBytecode(string Name, string Stage, string FilePath, byte[] Data, ShaderBytecodeFormat Format)
{
    public bool IsEmpty => Data.Length == 0;
}

/// <summary>Loads and caches DXBC/DXIL/SPIR-V artifacts produced by <c>Tools\compile-shaders.ps1</c>.</summary>
public sealed class ShaderBytecodeLibrary : IDisposable
{
    private static readonly byte[] SpirVMagic = [0x03, 0x02, 0x23, 0x07];
    private static readonly byte[] DxilMagic = "DXIL"u8.ToArray();

    private readonly Dictionary<string, ShaderBytecode> _cache = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public ShaderBytecodeLibrary(string? rootDirectory = null)
    {
        RootDirectory = string.IsNullOrWhiteSpace(rootDirectory) ? ResolveDefaultRoot() : Path.GetFullPath(rootDirectory);
    }

    public string RootDirectory { get; }

    public IReadOnlyCollection<string> LoadedNames => _cache.Keys;

    /// <summary>Loads <c>{name}.{stage}.cso</c> (Direct3D) or <c>{name}.spv</c> (Vulkan) from the artifact directory.</summary>
    public ShaderBytecode Load(string name, string stage)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(stage);

        string key = $"{name}.{stage}";
        if (_cache.TryGetValue(key, out var cached)) return cached;

        string csoPath = Path.Combine(RootDirectory, key + ".cso");
        string spvPath = Path.Combine(RootDirectory, key + ".spv");
        string path = File.Exists(csoPath) ? csoPath : spvPath;
        if (!File.Exists(path))
            throw new FileNotFoundException($"Compiled shader '{key}' was not found in '{RootDirectory}'. Run Tools/compile-shaders.ps1 first.", path);

        byte[] data = File.ReadAllBytes(path);
        if (data.Length < 4)
            throw new InvalidDataException($"Compiled shader '{path}' is truncated.");

        var format = DetectFormat(data);
        if (format == ShaderBytecodeFormat.Unknown)
            throw new InvalidDataException($"Compiled shader '{path}' is neither DXBC, DXIL, nor SPIR-V.");

        var result = new ShaderBytecode(name, stage, path, data, format);
        _cache[key] = result;
        return result;
    }

    public bool TryLoad(string name, string stage, out ShaderBytecode bytecode)
    {
        ThrowIfDisposed();
        try
        {
            bytecode = Load(name, stage);
            return true;
        }
        catch (Exception exception) when (exception is FileNotFoundException or InvalidDataException)
        {
            bytecode = null!;
            return false;
        }
    }

    /// <summary>Names that have a compiled artifact in <see cref="RootDirectory"/>.</summary>
    public IReadOnlyList<string> DiscoverArtifacts()
    {
        ThrowIfDisposed();
        if (!Directory.Exists(RootDirectory)) return [];
        return Directory.EnumerateFiles(RootDirectory)
            .Select(Path.GetFileName)
            .Where(static file => file is not null && (file.EndsWith(".cso", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".spv", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(static file => file, StringComparer.OrdinalIgnoreCase)
            .Cast<string>()
            .ToArray();
    }

    public static ShaderBytecodeFormat DetectFormat(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 8 && data.Length % 4 == 0)
        {
            uint magic = BitConverter.ToUInt32([data[0], data[1], data[2], data[3]]);
            if (magic == 0x07230203u) return ShaderBytecodeFormat.SpirV;
        }

        if (data.Length >= 4 && MemoryExtensions.SequenceEqual(data[..4], DxilMagic)) return ShaderBytecodeFormat.Dxil;
        if (data.Length >= 4 && MemoryExtensions.SequenceEqual(data[..4], "DXBC"u8)) return ShaderBytecodeFormat.Dxbc;
        if (data.Length >= 4 && MemoryExtensions.SequenceEqual(data[..4], SpirVMagic)) return ShaderBytecodeFormat.SpirV;
        return ShaderBytecodeFormat.Unknown;
    }

    private static string ResolveDefaultRoot()
    {
        string[] probes = [Environment.CurrentDirectory, AppContext.BaseDirectory];
        foreach (var start in probes)
        {
            var probe = start;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(probe); i++)
            {
                var candidate = Path.Combine(probe, "Engine", "Shaders", "Compiled");
                if (Directory.Exists(candidate)) return probe;
                probe = Path.GetDirectoryName(probe) ?? string.Empty;
            }
        }
        return Environment.CurrentDirectory;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ShaderBytecodeLibrary));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cache.Clear();
    }
}
