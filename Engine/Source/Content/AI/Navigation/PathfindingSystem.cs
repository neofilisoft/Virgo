using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.AI.Navigation;

/// <summary>Turns <see cref="PathRequest"/> components into <see cref="Path"/> routes on the fixed tick.</summary>
public sealed class PathfindingSystem : IVirgoSystem
{
    public PathfindingSystem(INavigationService? navigation = null, NavMesh? fallbackMesh = null)
    {
        Navigation = navigation;
        FallbackMesh = fallbackMesh;
    }

    public INavigationService? Navigation { get; set; }
    public NavMesh? FallbackMesh { get; set; }

    /// <summary>When true (default) the systems pulls the navmesh from <see cref="World"/> resources if it was not assigned directly.</summary>
    public bool ResolveFromWorld { get; set; } = true;

    /// <summary>When true (default) requests fall back to a direct start→goal line if no navmesh is available.</summary>
    public bool FallbackToStraightLine { get; set; } = true;

    public int PathsComputed { get; private set; }
    public int PathsFailed { get; private set; }

    public void Initialize(RuntimeHost runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        PathsComputed = 0;
        PathsFailed = 0;
    }

    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var world = runtime.World;
        if (ResolveFromWorld)
        {
            Navigation ??= world.GetResource<INavigationService>();
            FallbackMesh ??= world.GetResource<NavMesh>();
        }

        world.ForEach<PathRequest, Path, Transform3D>((Entity entity, ref PathRequest request, ref Path path, ref Transform3D transform) =>
        {
            if (!request.Pending && path.IsValid && path.Goal == request.Goal) return;
            Resolve(ref request, ref path, transform.Position);
        });
    }

    /// <summary>Assigns a new goal and queues the entity for a path query on the next tick.</summary>
    public bool RequestPath(World world, Entity entity, Vector3 goal)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!world.IsAlive(entity) || !world.Has<Path>(entity)) return false;

        if (world.TryGet<PathRequest>(entity, out var request)) request.Goal = goal;
        else request = PathRequest.To(goal);
        request.Pending = true;
        world.Set(entity, request);
        return true;
    }

    /// <summary>True when the last query for the entity could not produce a route.</summary>
    public bool LastQueryFailed(World world, Entity entity) =>
        world.TryGet<Path>(entity, out var path) && path.Failed;

    private void Resolve(ref PathRequest request, ref Path path, Vector3 start)
    {
        request.Pending = false;

        IReadOnlyList<Vector3>? route = null;
        if (Navigation is { HasNavMesh: true } && Navigation.TryFindPath(start, request.Goal, out var navRoute) && navRoute.Count > 0)
            route = navRoute;
        else if (FallbackMesh is not null && FallbackMesh.FindPath(start, request.Goal) is { Count: > 0 } meshRoute)
            route = meshRoute;
        else if (FallbackToStraightLine)
            route = [start, request.Goal];

        path.Goal = request.Goal;
        path.Version++;
        if (route is null)
        {
            path.Points = [];
            path.Index = 0;
            path.Failed = true;
            PathsFailed++;
            return;
        }

        path.Points = [.. route];
        path.Index = path.Points.Length > 1 ? 1 : 0;
        path.Failed = false;
        PathsComputed++;
    }
}
