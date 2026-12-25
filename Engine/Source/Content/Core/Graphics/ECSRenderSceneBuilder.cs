using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.Core.Graphics;

/// <summary>Builds immutable render input from the engine ECS at the game-to-render boundary.</summary>
public static class ECSRenderSceneBuilder
{
    public static RenderScene3D Build(World world, Color clearColor, IReadOnlyList<DirectionalLight>? lights = null,
        Func<int, Virgo.Core.Assets.ImportedModel?>? resolveMesh = null, IEnumerable<Particle3D>? particles = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var objects = new List<RenderObject3D>();
        var nodes = new Dictionary<Guid, (Transform3D Transform, Guid? Parent)>();
        var matrices = new Dictionary<Guid, Matrix>();
        var resolving = new HashSet<Guid>();
        world.ForEach<Transform3D, SceneNodeReference>((Entity _, ref Transform3D transform, ref SceneNodeReference node) =>
        {
            if (!nodes.TryAdd(node.NodeId, (transform, node.ParentId)))
                throw new InvalidDataException("Scene node identifiers must be unique in the world.");
        });

        Matrix Resolve(Guid id)
        {
            if (matrices.TryGetValue(id, out var cached)) return cached;
            if (!nodes.TryGetValue(id, out var node)) throw new InvalidDataException("Scene parent is missing from the world.");
            if (!resolving.Add(id)) throw new InvalidDataException("Scene hierarchy contains a cycle.");
            var matrix = LocalMatrix(node.Transform);
            if (node.Parent is Guid parent) matrix *= Resolve(parent);
            resolving.Remove(id);
            matrices.Add(id, matrix);
            return matrix;
        }

        world.ForEach<Transform3D, Mesh3D>((Entity entity, ref Transform3D transform, ref Mesh3D mesh) =>
        {
            var worldMatrix = world.TryGet<SceneNodeReference>(entity, out var node) ? Resolve(node.NodeId) : LocalMatrix(transform);
            if (mesh.MeshId == 0)
            {
                objects.Add(new RenderObject3D(Matrix.CreateScale(0.5f) * worldMatrix, mesh.Tint));
                return;
            }
            if (mesh.MeshId < 0) throw new InvalidDataException("Mesh IDs must be nonnegative.");
            var model = resolveMesh?.Invoke(mesh.MeshId)
                ?? throw new KeyNotFoundException($"Mesh ID {mesh.MeshId} is not registered.");
            objects.Add(new RenderObject3D(worldMatrix, mesh.Tint, model));
        });

        return new RenderScene3D
        {
            ClearColor = clearColor,
            Objects = objects,
            Lights = lights ?? [],
            Particles = particles?.ToArray() ?? []
        };
    }

    private static Matrix LocalMatrix(Transform3D transform)
    {
        var scale = transform.Scale == Vector3.Zero ? Vector3.One : transform.Scale;
        var rotation = Matrix.CreateFromYawPitchRoll(transform.Rotation.Y, transform.Rotation.X, transform.Rotation.Z);
        return Matrix.CreateScale(scale) * rotation * Matrix.CreateTranslation(transform.Position);
    }
}
