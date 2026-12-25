using System.Text.Json;
using Microsoft.Xna.Framework;
using Virgo.Core;
using Virgo.Core.ECS;

namespace Virgo.Runtime;

public sealed class SceneEntitySnapshot
{
    public Guid NodeId { get; set; }
    public Guid? ParentId { get; set; }
    public Vector3 Position { get; set; }
    public Vector3 Rotation { get; set; }
    public Vector3 Scale { get; set; } = Vector3.One;
    public Vector3? Velocity { get; set; }
    public int? MeshId { get; set; }
    public string? MeshTintHex { get; set; }
    public int? SpriteLayer { get; set; }
    public string? SpriteTintHex { get; set; }
}

public sealed class SceneSaveSnapshot
{
    public int FormatVersion { get; set; } = 1;
    public string SceneName { get; set; } = "Untitled Scene";
    public List<SceneEntitySnapshot> Entities { get; set; } = [];
}

/// <summary>Serializes and restores live ECS World scene state to and from JSON snapshots.</summary>
public static class SceneSaveSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, IncludeFields = true };

    public static SceneSaveSnapshot Capture(World world, string sceneName = "Untitled Scene")
    {
        ArgumentNullException.ThrowIfNull(world);
        var snapshot = new SceneSaveSnapshot { SceneName = sceneName };

        world.ForEach<Transform3D, Transform3D>((Entity entity, ref Transform3D transform, ref Transform3D _) =>
        {
            var entry = new SceneEntitySnapshot
            {
                Position = transform.Position,
                Rotation = transform.Rotation,
                Scale = transform.Scale == Vector3.Zero ? Vector3.One : transform.Scale
            };

            if (world.TryGet<SceneNodeReference>(entity, out var nodeRef))
            {
                entry.NodeId = nodeRef.NodeId;
                entry.ParentId = nodeRef.ParentId;
            }
            if (world.TryGet<Velocity3D>(entity, out var vel))
            {
                entry.Velocity = vel.Value;
            }
            if (world.TryGet<Mesh3D>(entity, out var mesh))
            {
                entry.MeshId = mesh.MeshId;
                entry.MeshTintHex = ColorUtils.ToHex(mesh.Tint);
            }
            if (world.TryGet<Sprite2D>(entity, out var sprite))
            {
                entry.SpriteLayer = sprite.Layer;
                entry.SpriteTintHex = ColorUtils.ToHex(sprite.Tint);
            }
            snapshot.Entities.Add(entry);
        });

        return snapshot;
    }

    public static void Restore(SceneSaveSnapshot snapshot, World world, bool replaceWorld = true)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(world);
        if (snapshot.FormatVersion != 1)
            throw new InvalidDataException($"Unsupported scene snapshot version {snapshot.FormatVersion}.");

        if (replaceWorld) world.Clear();
        foreach (var entry in snapshot.Entities)
        {
            var entity = world.Create();
            world.Set(entity, new Transform3D
            {
                Position = entry.Position,
                Rotation = entry.Rotation,
                Scale = entry.Scale == Vector3.Zero ? Vector3.One : entry.Scale
            });

            if (entry.NodeId != Guid.Empty)
                world.Set(entity, new SceneNodeReference { NodeId = entry.NodeId, ParentId = entry.ParentId });
            if (entry.Velocity is Vector3 vel)
                world.Set(entity, new Velocity3D { Value = vel });
            if (entry.MeshId is int meshId)
                world.Set(entity, new Mesh3D { MeshId = meshId, Tint = ColorUtils.FromHex(entry.MeshTintHex ?? "#FFFFFFFF") });
            if (entry.SpriteLayer is int layer)
                world.Set(entity, new Sprite2D { Layer = layer, Tint = ColorUtils.FromHex(entry.SpriteTintHex ?? "#FFFFFFFF") });
        }
    }

    public static void SaveToFile(SceneSaveSnapshot snapshot, string filePath)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var full = Path.GetFullPath(filePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = $"{full}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, JsonOptions));
        File.Move(temp, full, overwrite: true);
    }

    public static SceneSaveSnapshot LoadFromFile(string filePath) =>
        JsonSerializer.Deserialize<SceneSaveSnapshot>(File.ReadAllText(Path.GetFullPath(filePath)), JsonOptions)
        ?? throw new InvalidDataException("Scene snapshot file is empty.");
}
