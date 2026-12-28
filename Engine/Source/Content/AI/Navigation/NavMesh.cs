using Microsoft.Xna.Framework;

namespace Virgo.AI.Navigation;

/// <summary>Runtime navigation mesh over convex triangles, with adjacency and A* corridor search.</summary>
public sealed class NavMesh
{
    private readonly Dictionary<int, NavPolygon> _polygons;
    public NavMesh(IEnumerable<NavPolygon> polygons)
    {
        _polygons = polygons.ToDictionary(p => p.Id);
        foreach (var p in _polygons.Values)
        {
            if (p.Neighbours.Any(n => !_polygons.ContainsKey(n))) throw new ArgumentException($"Polygon {p.Id} references an unknown neighbour.");
            if (!float.IsFinite(p.TraversalCost) || p.TraversalCost < 0) throw new ArgumentOutOfRangeException(nameof(polygons), "Traversal costs must be finite and non-negative.");
        }
    }
    private readonly HashSet<int> _blocked = [];
    public IReadOnlyCollection<NavPolygon> Polygons => _polygons.Values;
    public bool SetBlocked(int polygonId, bool blocked)
    {
        if (!_polygons.ContainsKey(polygonId)) return false;
        if (blocked) _blocked.Add(polygonId); else _blocked.Remove(polygonId);
        return true;
    }
    public bool IsBlocked(int polygonId) => _blocked.Contains(polygonId);
    public bool TryGetPolygon(int polygonId, out NavPolygon polygon)
    {
        if (_polygons.TryGetValue(polygonId, out var found)) { polygon = found; return true; }
        polygon = null!;
        return false;
    }
    public NavPolygon? FindPolygon(Vector3 point) => _polygons.Values.FirstOrDefault(p => p.Contains(point));
    public IReadOnlyList<Vector3> FindPath(Vector3 start, Vector3 goal)
    {
        var source = FindPolygon(start); var target = FindPolygon(goal);
        if (source is null || target is null) return [];
        if (_blocked.Contains(source.Id) || _blocked.Contains(target.Id)) return [];
        var open = new PriorityQueue<int, float>(); var cameFrom = new Dictionary<int, int>(); var cost = new Dictionary<int, float> { [source.Id] = 0 };
        open.Enqueue(source.Id, Vector3.Distance(source.Center, target.Center));
        while (open.TryDequeue(out var current, out _))
        {
            if (current == target.Id) break;
            foreach (var next in _polygons[current].Neighbours)
            {
                if (_blocked.Contains(next)) continue;
                var nextCost = cost[current] + Vector3.Distance(_polygons[current].Center, _polygons[next].Center) * _polygons[next].TraversalCost;
                if (cost.TryGetValue(next, out var old) && nextCost >= old) continue;
                cost[next] = nextCost; cameFrom[next] = current;
                open.Enqueue(next, nextCost + Vector3.Distance(_polygons[next].Center, target.Center));
            }
        }
        if (source.Id != target.Id && !cameFrom.ContainsKey(target.Id)) return [];
        var route = new List<Vector3> { goal }; var cursor = target.Id;
        while (cursor != source.Id) { route.Add(_polygons[cursor].Center); cursor = cameFrom[cursor]; }
        route.Add(start); route.Reverse(); return route;
    }
}
