using Microsoft.Xna.Framework;

namespace Virgo.AI.Navigation;

public sealed record NavPolygon(int Id, Vector3 A, Vector3 B, Vector3 C, int[] Neighbours, float TraversalCost = 1f)
{
    public Vector3 Center => (A + B + C) / 3f;

    /// <summary>Full convex hull (up to six vertices) when the polygon came from a Detour navmesh; otherwise null and the A/B/C triangle is the hull.</summary>
    public Vector3[]? Hull { get; init; }

    public Vector3[] Vertices => Hull ?? [A, B, C];

    public bool Contains(Vector3 point)
    {
        var hull = Vertices;
        if (hull.Length <= 3) return ContainsTriangle(A, B, C, point);

        var inside = false;
        for (int i = 0, j = hull.Length - 1; i < hull.Length; j = i++)
        {
            var a = hull[i];
            var b = hull[j];
            var crosses = (a.Z > point.Z) != (b.Z > point.Z)
                && point.X < (b.X - a.X) * (point.Z - a.Z) / (b.Z - a.Z) + a.X;
            if (crosses) inside = !inside;
        }
        return inside;
    }

    private static bool ContainsTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 point)
    {
        var v0 = new Vector2(c.X - a.X, c.Z - a.Z);
        var v1 = new Vector2(b.X - a.X, b.Z - a.Z);
        var v2 = new Vector2(point.X - a.X, point.Z - a.Z);
        var dot00 = Vector2.Dot(v0, v0);
        var dot01 = Vector2.Dot(v0, v1);
        var dot02 = Vector2.Dot(v0, v2);
        var dot11 = Vector2.Dot(v1, v1);
        var dot12 = Vector2.Dot(v1, v2);
        var d = dot00 * dot11 - dot01 * dot01;
        if (MathF.Abs(d) < 1e-7f) return false;
        var u = (dot11 * dot02 - dot01 * dot12) / d;
        var v = (dot00 * dot12 - dot01 * dot02) / d;
        return u >= 0 && v >= 0 && u + v <= 1;
    }
}
