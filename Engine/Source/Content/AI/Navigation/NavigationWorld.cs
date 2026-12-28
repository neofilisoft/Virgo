using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.AI.Navigation;

/// <summary>
/// Level-scoped navigation owner: builds the navmesh, exposes it as <see cref="INavigationService.Navigation"/>
/// and publishes it (plus the triangle fallback <see cref="NavMesh"/>) as ECS <see cref="World"/> resources so the
/// navigation systems can resolve it on their own.
/// </summary>
public sealed class NavigationWorld
{
    public NavigationWorld(World world, INavigationService? navigation = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        World = world;
        Navigation = navigation ?? new NavigationService();
        Publish();
    }

    /// <summary>ECS world that receives the navigation resources.</summary>
    public World World { get; }

    /// <summary>Interface handed to AI systems; swap the implementation (Recast, DotRecast, custom) without touching consumers.</summary>
    public INavigationService Navigation { get; }

    /// <summary>Triangle-surface fallback published alongside the service, or null after a Detour bake.</summary>
    public NavMesh? Source { get; private set; }

    /// <summary>Builds the navmesh from a walkability grid and replaces any previous surface.</summary>
    public void LoadLevel(
        int width,
        int height,
        Func<int, int, bool> isWalkable,
        Func<int, int, float>? sampleHeight = null,
        float cellWorldSize = 1f,
        NavMeshBuildSettings? settings = null)
    {
        Navigation.BuildFromGrid(width, height, isWalkable, sampleHeight, cellWorldSize, settings);
        Source = null;
        Publish();
    }

    /// <summary>Builds the navmesh from arbitrary triangle geometry (level meshes).</summary>
    public void LoadMesh(ReadOnlySpan<Vector3> vertices, ReadOnlySpan<int> triangleIndices, NavMeshBuildSettings? settings = null)
    {
        Navigation.BuildFromMesh(vertices, triangleIndices, settings);
        Source = null;
        Publish();
    }

    /// <summary>Swaps in an already-built triangle navmesh, e.g. from <see cref="NavMeshBuilder.FromGrid"/>.</summary>
    public void LoadNavMesh(NavMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        Navigation.Rebuild(mesh);
        Source = mesh;
        Publish();
    }

    /// <summary>Registers the standard navigation systems in update order: pathfind → follow, then obstacles.</summary>
    public (PathfindingSystem Pathfinding, PathFollowSystem Follow, NavObstacleSystem Obstacles) AddSystems(RuntimeHost runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var obstacles = new NavObstacleSystem(Navigation, Source);
        var pathfinding = new PathfindingSystem(Navigation, Source);
        var follow = new PathFollowSystem();
        runtime.AddSystem(obstacles);
        runtime.AddSystem(pathfinding);
        runtime.AddSystem(follow);
        return (pathfinding, follow, obstacles);
    }

    /// <summary>Spawns an agent entity that walks to <paramref name="goal"/> using the published navmesh.</summary>
    public Entity SpawnAgent(Vector3 position, Vector3 goal, NavAgent? agent = null)
    {
        var entity = World.Create();
        World.Set(entity, Transform3D.FromPosition(position));
        World.Set(entity, agent ?? NavAgent.Default);
        World.Set(entity, PathRequest.To(goal));
        World.Set(entity, new Path { Points = [], Version = 0 });
        return entity;
    }

    private void Publish()
    {
        World.SetResource(Navigation);
        if (Source is not null) World.SetResource(Source);
        else World.RemoveResource<NavMesh>();
    }
}
