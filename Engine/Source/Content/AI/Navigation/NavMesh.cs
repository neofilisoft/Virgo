using Microsoft.Xna.Framework;

namespace Virgo.AI.Navigation;

public sealed record NavPolygon(int Id, Vector3 A, Vector3 B, Vector3 C, int[] Neighbours, float TraversalCost = 1f)
{
    public Vector3 Center => (A + B + C) / 3f;
    public bool Contains(Vector3 point)
    {
        var v0 = new Vector2(C.X - A.X, C.Z - A.Z); var v1 = new Vector2(B.X - A.X, B.Z - A.Z); var v2 = new Vector2(point.X - A.X, point.Z - A.Z);
        var dot00 = Vector2.Dot(v0, v0); var dot01 = Vector2.Dot(v0, v1); var dot02 = Vector2.Dot(v0, v2); var dot11 = Vector2.Dot(v1, v1); var dot12 = Vector2.Dot(v1, v2);
        var d = dot00 * dot11 - dot01 * dot01; if (MathF.Abs(d) < 1e-7f) return false;
        var u = (dot11 * dot02 - dot01 * dot12) / d; var v = (dot00 * dot12 - dot01 * dot02) / d;
        return u >= 0 && v >= 0 && u + v <= 1;
    }
}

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
    public bool SetBlocked(int polygonId, bool blocked)
    {
        if (!_polygons.ContainsKey(polygonId)) return false;
        if (blocked) _blocked.Add(polygonId); else _blocked.Remove(polygonId);
        return true;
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
