namespace Virgo.Core.Graphics;

public sealed class ShaderSource
{
    public string Vertex { get; }
    public string Fragment { get; }

    public string? Name { get; }

    public ShaderSource(string projectRoot, string vertexRelativePath, string fragmentRelativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));
        Vertex = ReadContained(root, vertexRelativePath);
        Fragment = ReadContained(root, fragmentRelativePath);
    }

    /// <summary>Creates a source pair from in-memory stage text, used by <c>.vgsh</c> containers.</summary>
    public ShaderSource(string name, string vertexSource, string fragmentSource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(vertexSource);
        ArgumentNullException.ThrowIfNull(fragmentSource);
        Name = name;
        Vertex = vertexSource;
        Fragment = fragmentSource;
    }

    private static string ReadContained(string root, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new ArgumentException("Shader path must be project relative.", nameof(relative));
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var rootPrefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Shader file must stay inside the project.");
        return File.ReadAllText(full);
    }
}
