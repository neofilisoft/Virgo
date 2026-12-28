using Microsoft.Xna.Framework;

namespace Virgo.AI.Navigation;

/// <summary>Component that asks <see cref="PathfindingSystem"/> for a route to <see cref="Goal"/>.</summary>
public struct PathRequest
{
    public Vector3 Goal;

    /// <summary>Set by requesters (and by <see cref="PathfindingSystem.RequestPath"/>) to force a fresh query.</summary>
    public bool Pending;

    public static PathRequest To(Vector3 goal) => new() { Goal = goal, Pending = true };
}

/// <summary>Component holding the current route and the waypoint cursor advanced by <see cref="PathFollowSystem"/>.</summary>
/// <remarks>Named <c>Path</c> on purpose: files that also use <c>System.IO.Path</c> must fully qualify one of them.</remarks>
public struct Path
{
    public Vector3[] Points;
    public int Index;
    public Vector3 Goal;
    public bool Failed;

    /// <summary>Incremented whenever <see cref="Points"/> is replaced so listeners can detect a fresh route.</summary>
    public int Version;

    public readonly bool IsValid => Points is { Length: > 0 } && Index < Points.Length;
    public readonly bool IsComplete => Points is not { Length: > 0 } || Index >= Points.Length;

    public readonly bool TryGetWaypoint(out Vector3 waypoint)
    {
        if (IsValid) { waypoint = Points[Index]; return true; }
        waypoint = default;
        return false;
    }
}

/// <summary>Component configuring how an entity follows a <see cref="Path"/>.</summary>
public struct NavAgent
{
    public float Speed;
    public float Radius;
    public float ArrivalRadius;

    public static NavAgent Default => new()
    {
        Speed = 3f,
        Radius = 0.35f,
        ArrivalRadius = 0.15f
    };
}

/// <summary>Component marking a dynamic blocker that stamps navigation polygons as blocked while active.</summary>
public struct NavObstacle
{
    public float Radius;
    public bool Active;

    public static NavObstacle At(float radius = 0f) => new() { Radius = radius, Active = true };
}
