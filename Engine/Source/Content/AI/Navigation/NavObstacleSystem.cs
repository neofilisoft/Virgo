using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.AI.Navigation;

/// <summary>Stamps <see cref="NavObstacle"/> entities onto navigation polygons so path queries route around them.</summary>
public sealed class NavObstacleSystem : IVirgoSystem
{
    private readonly HashSet<int> _blocked = [];
    private readonly HashSet<int> _wanted = [];
    private readonly List<int> _stale = [];

    /// <summary>Search half extents used to probe polygons around an obstacle origin.</summary>
    public Vector3 SearchHalfExtents { get; set; } = new(0.5f, 2f, 0.5f);

    /// <summary>When true (default) the navmesh is pulled from <see cref="World"/> resources if not assigned.</summary>
    public bool ResolveFromWorld { get; set; } = true;

    public INavigationService? Navigation { get; set; }
    public NavMesh? FallbackMesh { get; set; }

    public int BlockedPolygonCount => _blocked.Count;

    public NavObstacleSystem(INavigationService? navigation = null, NavMesh? fallbackMesh = null)
    {
        Navigation = navigation;
        FallbackMesh = fallbackMesh;
    }

    public void Initialize(RuntimeHost runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _blocked.Clear();
        _wanted.Clear();
        _stale.Clear();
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
        if (Navigation is null && FallbackMesh is null) return;

        _wanted.Clear();
        world.ForEach<NavObstacle, Transform3D>((Entity _, ref NavObstacle obstacle, ref Transform3D transform) =>
        {
            if (!obstacle.Active) return;
            CollectObstaclePolygons(transform.Position, obstacle.Radius);
        });

        _stale.Clear();
        foreach (var polygon in _blocked)
        {
            if (!_wanted.Contains(polygon)) _stale.Add(polygon);
        }

        foreach (var polygon in _stale)
        {
            if (!_blocked.Remove(polygon)) continue;
            if (Navigation is not null) Navigation.SetBlocked(polygon, false);
            else FallbackMesh?.SetBlocked(polygon, false);
        }

        foreach (var polygon in _wanted)
        {
            if (!_blocked.Add(polygon)) continue;
            if (Navigation is not null) Navigation.SetBlocked(polygon, true);
            else FallbackMesh?.SetBlocked(polygon, true);
        }
    }

    /// <summary>Polygons currently blocked by obstacle entities.</summary>
    public IEnumerable<int> BlockedPolygons => _blocked;

    /// <summary>Drops every blocker this system applied.</summary>
    public void ClearBlockers()
    {
        foreach (var polygon in _blocked)
        {
            if (Navigation is not null) Navigation.SetBlocked(polygon, false);
            else FallbackMesh?.SetBlocked(polygon, false);
        }
        _blocked.Clear();
        _wanted.Clear();
    }

    private void CollectObstaclePolygons(Vector3 position, float radius)
    {
        if (Navigation is not null)
        {
            if (Navigation.FindPolygon(position) is { } own) _wanted.Add(own.Id);
            if (radius > 0f)
            {
                foreach (var polygon in Navigation.Polygons)
                {
                    if (!OverlapsHorizontally(position, radius, polygon)) continue;
                    _wanted.Add(polygon.Id);
                }
            }
            return;
        }

        if (FallbackMesh is null) return;
        foreach (var polygon in FallbackMesh.Polygons)
        {
            if (radius > 0f ? !OverlapsHorizontally(position, radius, polygon) : !polygon.Contains(position)) continue;
            _wanted.Add(polygon.Id);
        }
    }

    private bool OverlapsHorizontally(Vector3 position, float radius, NavPolygon polygon)
    {
        foreach (var vertex in polygon.Vertices)
        {
            var offset = new Vector2(vertex.X - position.X, vertex.Z - position.Z);
            if (MathF.Abs(vertex.Y - position.Y) > SearchHalfExtents.Y) continue;
            if (offset.LengthSquared() <= radius * radius) return true;
        }

        return polygon.Contains(position);
    }
}
