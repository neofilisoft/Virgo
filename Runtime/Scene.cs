using System.Text.Json;
using System.Globalization;
using Microsoft.Xna.Framework;
using Virgo.Core.ECS;

namespace Virgo.Runtime;

public sealed class VirgoScene
{
    public string Name { get; set; } = "Untitled Scene";
    public List<SceneNode> Nodes { get; set; } = [];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, IncludeFields = true };

    public static VirgoScene Load(string file) => JsonSerializer.Deserialize<VirgoScene>(File.ReadAllText(file), JsonOptions)
        ?? throw new InvalidDataException("Scene file contains no scene.");

    public void Save(string file)
    {
        var fullPath = Path.GetFullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, JsonSerializer.Serialize(this, JsonOptions));
    }

    public void Validate()
    {
        if (Nodes is null) throw new InvalidDataException("Scene nodes cannot be null.");
        var ids = new HashSet<Guid>();
        foreach (var node in Nodes)
        {
            if (node is null || node.Id == Guid.Empty || !ids.Add(node.Id)) throw new InvalidDataException("Scene node identifiers must be unique and non-empty.");
            if (!IsFinite(node.Position) || !IsFinite(node.Rotation) || !IsFinite(node.Scale) ||
                node.Scale.X == 0 || node.Scale.Y == 0 || node.Scale.Z == 0 || node.MeshId < 0)
                throw new InvalidDataException($"Scene node '{node.Name}' has an invalid transform or mesh ID.");
            _ = node.GetTint();
        }
        foreach (var node in Nodes)
            if (node.ParentId is Guid parent && !ids.Contains(parent)) throw new InvalidDataException($"Scene node '{node.Name}' has a missing parent.");
        var parents = Nodes.ToDictionary(node => node.Id, node => node.ParentId);
        var complete = new HashSet<Guid>();
        foreach (var node in Nodes)
        {
            var path = new HashSet<Guid>();
            Guid? current = node.Id;
            while (current is Guid id && !complete.Contains(id))
            {
                if (!path.Add(id)) throw new InvalidDataException("Scene hierarchy contains a cycle.");
                current = parents[id];
            }
            complete.UnionWith(path);
        }
    }

    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    public void Instantiate(World world, bool replaceWorld = true)
    {
        Validate();
        if (replaceWorld) world.Clear();
        foreach (var node in Nodes)
        {
            var entity = world.Create();
            world.Set(entity, new Transform3D { Position = node.Position, Rotation = node.Rotation, Scale = node.Scale });
            world.Set(entity, new SceneNodeReference { NodeId = node.Id, ParentId = node.ParentId });
            if (node.MeshId is int meshId) world.Set(entity, new Mesh3D { MeshId = meshId, Tint = node.GetTint() });
        }
    }
}

public sealed class SceneNode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "Node";
    public string Kind { get; set; } = "Entity";
    public Vector3 Position { get; set; }
    public Vector3 Rotation { get; set; }
    public Vector3 Scale { get; set; } = Vector3.One;
    public int? MeshId { get; set; }
    public string TintHex { get; set; } = "#FFFFFFFF";

    public Color GetTint()
    {
        if (string.IsNullOrWhiteSpace(TintHex) || TintHex[0] != '#' || (TintHex.Length != 7 && TintHex.Length != 9) ||
            !uint.TryParse(TintHex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException($"Scene node '{Name}' has an invalid tint. Use #RRGGBB or #RRGGBBAA.");
        if (TintHex.Length == 7) value = (value << 8) | 255;
        return new Color((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }
}

public struct SceneNodeReference
{
    public Guid NodeId;
    public Guid? ParentId;
}
