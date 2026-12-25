using Microsoft.Xna.Framework;
using Virgo.Core.Assets;

namespace Virgo.Core.Graphics;

/// <summary>Resolved scene data consumed by the 3D renderer for one frame.</summary>
public sealed class RenderScene3D
{
    public Color ClearColor { get; init; } = new(75, 126, 181);
    public IReadOnlyList<RenderObject3D> Objects { get; init; } = [];
    public IReadOnlyList<DirectionalLight> Lights { get; init; } = [];
    public IReadOnlyList<Particle3D> Particles { get; init; } = [];
}

/// <summary>Render-facing transform, geometry and base color for one scene object.</summary>
public sealed record MeshLod3D(float MaxDistance, ImportedModel Mesh);

public sealed record RenderObject3D(Matrix World, Color Tint, ImportedModel? Mesh = null, Material3D? Material = null)
{
    /// <summary>Local-space sphere used for view-frustum culling. Null derives bounds from the base mesh.</summary>
    public BoundingSphere? LocalBounds { get; init; }

    /// <summary>Optional LODs ordered by increasing maximum camera distance.</summary>
    public IReadOnlyList<MeshLod3D> MeshLods { get; init; } = [];

    /// <summary>Optional GPU skinning matrices from SkeletonAnimator.SkinMatrices().</summary>
    public Matrix[]? BoneMatrices { get; init; }
}
