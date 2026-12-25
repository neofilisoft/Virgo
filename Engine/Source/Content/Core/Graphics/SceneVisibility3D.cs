using Microsoft.Xna.Framework;

namespace Virgo.Core.Graphics;

/// <summary>Applies view-frustum culling and distance-based mesh LOD selection to render input.</summary>
public static class SceneVisibility3D
{
    public static RenderScene3D Prepare(RenderScene3D scene, BoundingFrustum frustum, Vector3 cameraPosition)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(frustum);
        if (!IsFinite(cameraPosition)) throw new ArgumentException("Camera position must be finite.", nameof(cameraPosition));

        var visible = new List<RenderObject3D>(scene.Objects.Count);
        foreach (var item in scene.Objects)
        {
            ValidateLods(item.MeshLods);
            var localBounds = item.LocalBounds ?? DeriveBounds(item.Mesh);
            var worldBounds = localBounds.Transform(item.World);
            if (frustum.Contains(worldBounds) == ContainmentType.Disjoint) continue;

            var distance = Vector3.Distance(cameraPosition, worldBounds.Center);
            var selectedMesh = item.Mesh;
            foreach (var lod in item.MeshLods)
            {
                selectedMesh = lod.Mesh;
                if (distance <= lod.MaxDistance) break;
            }
            visible.Add(item with { Mesh = selectedMesh });
        }

        return new RenderScene3D
        {
            ClearColor = scene.ClearColor,
            Lights = scene.Lights,
            Particles = scene.Particles,
            Objects = visible
        };
    }

    private static BoundingSphere DeriveBounds(Virgo.Core.Assets.ImportedModel? mesh)
    {
        if (mesh is null || mesh.VertexData.Length < 8 || mesh.VertexData.Length % 8 != 0)
            return new BoundingSphere(Vector3.Zero, MathF.Sqrt(3f));

        var count = mesh.VertexData.Length / 8;
        var center = Vector3.Zero;
        for (var i = 0; i < count; i++)
            center += new Vector3(mesh.VertexData[i * 8], mesh.VertexData[i * 8 + 1], mesh.VertexData[i * 8 + 2]);
        center /= count;

        var radiusSquared = 0f;
        for (var i = 0; i < count; i++)
        {
            var position = new Vector3(mesh.VertexData[i * 8], mesh.VertexData[i * 8 + 1], mesh.VertexData[i * 8 + 2]);
            radiusSquared = MathF.Max(radiusSquared, Vector3.DistanceSquared(center, position));
        }
        return new BoundingSphere(center, MathF.Sqrt(radiusSquared));
    }

    private static void ValidateLods(IReadOnlyList<MeshLod3D> lods)
    {
        var previousDistance = 0f;
        foreach (var lod in lods)
        {
            if (!float.IsFinite(lod.MaxDistance) || lod.MaxDistance <= previousDistance || lod.Mesh is null)
                throw new InvalidDataException("Mesh LODs need non-null meshes and strictly increasing finite distance thresholds.");
            previousDistance = lod.MaxDistance;
        }
    }

    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
