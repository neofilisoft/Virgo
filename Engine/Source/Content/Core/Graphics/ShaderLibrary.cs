using System.Text.RegularExpressions;
using Virgo.Framework;

namespace Virgo.Core.Graphics;

public readonly record struct ShaderValidationResult(bool IsValid, IReadOnlyList<string> Errors);

/// <summary>Loads, validates, and caches GLSL shader pairs from a project or engine Shaders directory.</summary>
public sealed class ShaderLibrary : IDisposable
{
    private readonly string _rootDirectory;
    private readonly Dictionary<string, ShaderSource> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ShaderContainer> _containers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, glslShaderProgram> _programs = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public string RootDirectory => _rootDirectory;

    public ShaderLibrary(string? rootDirectory = null)
    {
        _rootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
            ? ResolveDefaultRoot()
            : Path.GetFullPath(rootDirectory);
    }

    /// <summary>Loads a <c>.vgsh</c> container, preferring project relative copies over engine copies.</summary>
    public ShaderContainer LoadContainer(string name)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (_containers.TryGetValue(name, out var cached)) return cached;

        foreach (var relative in new[]
                 {
                     Path.Combine("Engine", "Shaders", $"{name}{ShaderContainer.Extension}"),
                     Path.Combine("Shaders", $"{name}{ShaderContainer.Extension}"),
                     $"{name}{ShaderContainer.Extension}"
                 })
        {
            var candidate = Path.Combine(_rootDirectory, relative);
            if (!File.Exists(candidate)) continue;
            var container = ShaderContainer.Load(candidate);
            _containers[name] = container;
            return container;
        }

        throw new FileNotFoundException($"Shader container '{name}{ShaderContainer.Extension}' was not found under '{_rootDirectory}'.");
    }

    public bool TryLoadContainer(string name, out ShaderContainer container)
    {
        ThrowIfDisposed();
        try
        {
            container = LoadContainer(name);
            return true;
        }
        catch (FileNotFoundException)
        {
            container = null!;
            return false;
        }
    }

    public ShaderSource LoadSource(string name, string? vertexRelativePath = null, string? fragmentRelativePath = null)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (_sources.TryGetValue(name, out var cached))
            return cached;

        // A .vgsh container wins when present; the split file layout stays as a fallback for projects mid-migration.
        if (vertexRelativePath is null && fragmentRelativePath is null && TryLoadContainer(name, out var container))
        {
            var containerSource = new ShaderSource(
                name,
                container.RequireStage(ShaderStageKind.Vertex, ShaderTargetLanguage.Glsl),
                container.RequireStage(ShaderStageKind.Fragment, ShaderTargetLanguage.Glsl));

            var containerValidation = ValidatePair(containerSource.Vertex, containerSource.Fragment);
            if (!containerValidation.IsValid)
                throw new InvalidDataException($"Shader '{name}' failed validation: {string.Join("; ", containerValidation.Errors)}");

            _sources[name] = containerSource;
            return containerSource;
        }

        var vertPath = vertexRelativePath ?? Path.Combine("Engine", "Shaders", "GLSL", $"{name}.vert");
        var fragPath = fragmentRelativePath ?? Path.Combine("Engine", "Shaders", "GLSL", $"{name}.frag");

        if (!File.Exists(Path.Combine(_rootDirectory, vertPath)))
        {
            var legacyVert = Path.Combine("Engine", "Shaders", $"{name}.vert");
            var legacyFrag = Path.Combine("Engine", "Shaders", $"{name}.frag");
            if (File.Exists(Path.Combine(_rootDirectory, legacyVert)))
            {
                vertPath = legacyVert;
                fragPath = legacyFrag;
            }
            else if (File.Exists(Path.Combine(_rootDirectory, $"{name}.vert")))
            {
                vertPath = $"{name}.vert";
                fragPath = $"{name}.frag";
            }
        }

        var source = new ShaderSource(_rootDirectory, vertPath, fragPath);
        var validation = ValidatePair(source.Vertex, source.Fragment);
        if (!validation.IsValid)
            throw new InvalidDataException($"Shader '{name}' failed validation: {string.Join("; ", validation.Errors)}");

        _sources[name] = source;
        return source;
    }

    public glslShaderProgram GetOrCompile(string name)
    {
        ThrowIfDisposed();
        if (_programs.TryGetValue(name, out var compiled))
            return compiled;

        var source = LoadSource(name);
        var program = glslShaderProgram.Compile(source.Vertex, source.Fragment);
        _programs[name] = program;
        return program;
    }

    public IReadOnlyList<string> DiscoverShaderNames()
    {
        var shaderDir = Directory.Exists(Path.Combine(_rootDirectory, "Engine", "Shaders", "GLSL"))
            ? Path.Combine(_rootDirectory, "Engine", "Shaders", "GLSL")
            : Directory.Exists(Path.Combine(_rootDirectory, "Engine", "Shaders"))
                ? Path.Combine(_rootDirectory, "Engine", "Shaders")
                : _rootDirectory;
        if (!Directory.Exists(shaderDir))
            return [];

        var verts = Directory.EnumerateFiles(shaderDir, "*.vert", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileNameWithoutExtension)
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return Directory.EnumerateFiles(shaderDir, "*.frag", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => !string.IsNullOrWhiteSpace(n) && verts.Contains(n!))
            .Cast<string>()
            .OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static int? GetglslVersion(string source)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        var match = Regex.Match(source, @"^\s*#version\s+(\d{3})", RegexOptions.Multiline);
        return match.Success && int.TryParse(match.Groups[1].Value, out int version) ? version : null;
    }

    public static ShaderValidationResult ValidatePair(string vertexSource, string fragmentSource)
    {
        var errors = new List<string>();
        ValidateStage(vertexSource, "vertex", errors);
        ValidateStage(fragmentSource, "fragment", errors);
        return new ShaderValidationResult(errors.Count == 0, errors);
    }

    private static void ValidateStage(string source, string stage, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            errors.Add($"{stage} shader source is empty.");
            return;
        }
        int? version = GetglslVersion(source);
        if (version is null)
            errors.Add($"{stage} shader is missing a valid #version directive.");
        else if (version < 330)
            errors.Add($"{stage} shader GLSL version {version} is below minimum 330 core.");
        if (!Regex.IsMatch(source, @"\bvoid\s+main\s*\("))
            errors.Add($"{stage} shader is missing void main().");

        int depth = 0;
        foreach (char ch in source)
        {
            if (ch == '{') depth++;
            else if (ch == '}') depth--;
            if (depth < 0)
            {
                errors.Add($"{stage} shader has an unmatched closing brace.");
                return;
            }
        }
        if (depth != 0)
            errors.Add($"{stage} shader has {depth} unclosed brace(s).");
    }

    private static string ResolveDefaultRoot()
    {
        string[] probeStarts = [Environment.CurrentDirectory, AppContext.BaseDirectory];
        foreach (var start in probeStarts)
        {
            var probe = start;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(probe); i++)
            {
                if (Directory.Exists(Path.Combine(probe, "Engine", "Shaders")))
                    return probe;
                probe = Path.GetDirectoryName(probe) ?? string.Empty;
            }
        }
        return Environment.CurrentDirectory;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ShaderLibrary));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var program in _programs.Values)
            program.Dispose();
        _programs.Clear();
        _sources.Clear();
    }
}
