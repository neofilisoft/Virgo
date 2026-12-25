using Microsoft.Xna.Framework;

namespace Virgo.AI.Navigation;

/// <summary>Builds a triangle navigation surface from a regular height grid. Blocked cells are omitted.</summary>
public static class NavMeshBuilder
{
    public static NavMesh FromGrid(int width, int height, Func<int, int, bool> isWalkable, Func<int, int, float>? sampleHeight = null)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width));
        sampleHeight ??= (_, _) => 0;
        var polys = new List<NavPolygon>(); var cells = new Dictionary<(int x, int y, int half), int>(); var id = 0;
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            if (!isWalkable(x, y)) continue;
            var p00 = V(x,y); var p10=V(x+1,y); var p01=V(x,y+1); var p11=V(x+1,y+1);
            cells[(x,y,0)] = id; polys.Add(new NavPolygon(id++, p00,p10,p11, []));
            cells[(x,y,1)] = id; polys.Add(new NavPolygon(id++, p00,p11,p01, []));
        }
        var result = new List<NavPolygon>(polys.Count);
        foreach (var p in polys)
        {
            var neighbours = new HashSet<int>();
            foreach (var other in polys)
                if (other.Id != p.Id && SharedEdgeLength(p, other) > 1e-4f) neighbours.Add(other.Id);
            result.Add(p with { Neighbours = neighbours.ToArray() });
        }
        return new NavMesh(result);
        Vector3 V(int x,int y)=>new(x,sampleHeight(x,y),y);
    }

    private static float SharedEdgeLength(NavPolygon a, NavPolygon b)
    {
        Span<Vector3> av = stackalloc Vector3[] { a.A, a.B, a.C };
        Span<Vector3> bv = stackalloc Vector3[] { b.A, b.B, b.C };
        Span<Vector3> shared = stackalloc Vector3[2]; var count = 0;
        foreach (var p in av)
            foreach (var q in bv)
                if (Vector2.DistanceSquared(new(p.X,p.Z),new(q.X,q.Z)) < 1e-8f && (count == 0 || Vector2.DistanceSquared(new(p.X,p.Z),new(shared[0].X,shared[0].Z)) >= 1e-8f))
                { if (count < 2) shared[count++] = p; }
        return count == 2 ? Vector2.Distance(new(shared[0].X,shared[0].Z),new(shared[1].X,shared[1].Z)) : 0;
    }
}
