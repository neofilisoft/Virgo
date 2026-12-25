using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace Virgo.Runtime.Levels;

public sealed class GridLevelDefinition
{
    public string Name { get; init; } = "Grid Level";
    public float CellSize { get; init; } = 1f;
    public Vector3 Origin { get; init; }
    public string[] Rows { get; init; } = [];
    public Dictionary<string, GridTileDefinition> Tiles { get; init; } = [];
}

public sealed class GridTileDefinition
{
    public string? Name { get; init; }
    public int? MeshId { get; init; }
    public float Height { get; init; } = 1f;
    public float Elevation { get; init; }
    public string TintHex { get; init; } = "#FFFFFF";
}

/// <summary>Loads rectangular grid levels as scenes of centered, scaled unit meshes.</summary>
public static class GridLevelLoader
{
    private const int MaxCells = 1_000_000;
    private static readonly JsonSerializerOptions JsonOptions = new() { IncludeFields = true, PropertyNameCaseInsensitive = true, WriteIndented = true };

    public static GridLevelDefinition Load(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        using var stream = File.OpenRead(file);
        var level = JsonSerializer.Deserialize<GridLevelDefinition>(stream, JsonOptions)
            ?? throw new InvalidDataException("Level file contains no grid definition.");
        Validate(level);
        return level;
    }

    public static GridLevelDefinition LoadFromProject(string projectRoot, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        if (Path.IsPathRooted(relativePath)) throw new InvalidDataException("Level paths must be project relative.");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));
        var path = Path.GetFullPath(Path.Combine(root, relativePath));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, comparison))
            throw new InvalidDataException("Level path escapes the project directory.");
        return Load(path);
    }

    public static void Save(GridLevelDefinition level, string file)
    {
        Validate(level);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        var path = Path.GetFullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        JsonSerializer.Serialize(stream, level, JsonOptions);
    }

    public static void LoadInto(RuntimeHost runtime, string file)
    {
        LoadInto(runtime, Load(file));
    }

    public static void LoadInto(RuntimeHost runtime, GridLevelDefinition level)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        runtime.LoadScene(ToScene(level));
    }

    public static VirgoScene ToScene(GridLevelDefinition level)
    {
        Validate(level);
        var scene = new VirgoScene { Name = level.Name };
        for (var z = 0; z < level.Rows.Length; z++)
        for (var x = 0; x < level.Rows[z].Length; x++)
        {
            var symbol = level.Rows[z][x].ToString();
            var tile = level.Tiles[symbol];
            scene.Nodes.Add(new SceneNode
            {
                Id = CellId(level.Name, x, z),
                Name = $"{tile.Name ?? symbol} ({x}, {z})",
                Position = level.Origin + new Vector3((x + 0.5f) * level.CellSize, tile.Elevation + tile.Height * 0.5f, (z + 0.5f) * level.CellSize),
                Scale = new Vector3(level.CellSize, tile.Height, level.CellSize),
                MeshId = tile.MeshId,
                TintHex = tile.TintHex
            });
        }
        scene.Validate();
        return scene;
    }

    public static void Validate(GridLevelDefinition level)
    {
        ArgumentNullException.ThrowIfNull(level);
        if (string.IsNullOrWhiteSpace(level.Name) || !float.IsFinite(level.CellSize) || level.CellSize <= 0 || !Finite(level.Origin))
            throw new InvalidDataException("Level name, cell size and origin must be valid.");
        if (level.Rows is null || level.Rows.Length == 0 || string.IsNullOrEmpty(level.Rows[0]) || level.Tiles is null)
            throw new InvalidDataException("Level must contain rows and tile definitions.");
        var width = level.Rows[0].Length;
        if ((long)width * level.Rows.Length > MaxCells) throw new InvalidDataException("Level exceeds the maximum cell count.");
        foreach (var row in level.Rows)
        {
            if (row is null || row.Length != width) throw new InvalidDataException("Level rows must be rectangular.");
            foreach (var symbol in row)
                if (!level.Tiles.ContainsKey(symbol.ToString())) throw new InvalidDataException($"No tile definition for '{symbol}'.");
        }
        foreach (var (symbol, tile) in level.Tiles)
        {
            if (symbol.Length != 1 || tile is null || tile.MeshId < 0 || !float.IsFinite(tile.Height) || tile.Height <= 0 ||
                !float.IsFinite(tile.Elevation) || !ValidTint(tile.TintHex))
                throw new InvalidDataException($"Tile definition '{symbol}' is invalid.");
        }
        var extent = level.Origin + new Vector3(width * level.CellSize, 0, level.Rows.Length * level.CellSize);
        if (!Finite(extent) || level.Tiles.Values.Any(tile => !float.IsFinite(level.Origin.Y + tile.Elevation + tile.Height * 0.5f)))
            throw new InvalidDataException("Level dimensions exceed the supported coordinate range.");
    }

    private static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static bool ValidTint(string? value) => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);

    private static Guid CellId(string name, int x, int z)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{name}\0{x}\0{z}"));
        return new Guid(hash.AsSpan(0, 16));
    }
}
