using Microsoft.Xna.Framework;

namespace Virgo.AI.Navigation;

public sealed record NavMeshBuildSettings(
    float CellSize = 0.25f,
    float CellHeight = 0.2f,
    float AgentHeight = 1.8f,
    float AgentRadius = 0.35f,
    float AgentMaxClimb = 0.45f,
    float AgentMaxSlopeDegrees = 45f,
    int RegionMinSize = 8,
    int RegionMergeSize = 20,
    float EdgeMaxLen = 12f,
    float EdgeMaxError = 1.3f,
    int VertsPerPoly = 6,
    float DetailSampleDist = 6f,
    float DetailSampleMaxError = 1f);

public sealed record NavRaycastResult(bool Hit, Vector3 HitPoint, float Distance);

/// <summary>Engine-wide navigation contract consumed by AI, NPC, and gameplay systems.</summary>
public interface INavigationService
{
    bool HasNavMesh { get; }

    /// <summary>Stable convex polygons addressed by the <see cref="SetBlocked"/> API; empty until a navmesh exists.</summary>
    IReadOnlyCollection<NavPolygon> Polygons { get; }

    void BuildFromMesh(ReadOnlySpan<Vector3> vertices, ReadOnlySpan<int> triangleIndices, NavMeshBuildSettings? settings = null);

    void BuildFromGrid(
        int width,
        int height,
        Func<int, int, bool> isWalkable,
        Func<int, int, float>? sampleHeight = null,
        float cellWorldSize = 1f,
        NavMeshBuildSettings? settings = null);

    bool TryFindPath(Vector3 start, Vector3 goal, out IReadOnlyList<Vector3> waypoints);

    bool SampleClosestPoint(Vector3 point, Vector3 searchHalfExtents, out Vector3 closestPoint);

    NavRaycastResult Raycast(Vector3 start, Vector3 end);

    /// <summary>Finds the navigation polygon under a world position (ignoring blocked state).</summary>
    NavPolygon? FindPolygon(Vector3 point);

    /// <summary>Blocks or unblocks a single polygon so path queries route around it.</summary>
    bool SetBlocked(int polygonId, bool blocked);

    /// <summary>Replaces the active navigation surface, typically after a level or map change.</summary>
    void Rebuild(NavMesh newMesh);

    void SetAreaBlocked(int areaId, bool blocked);
}
