using Microsoft.Xna.Framework;

namespace Virgo.Core.Physics;

public readonly record struct RaycastHit(
    bool Hit,
    float Distance,
    Vector3 Point,
    Vector3 Normal,
    uint BodyId = 0)
{
    public static RaycastHit Miss => new(false, 0f, Vector3.Zero, Vector3.Zero, 0);
}

/// <summary>Analytic 3D raycasting utilities and Jolt physics raycast helpers.</summary>
public static class Raycaster
{
    public static Ray ScreenPointToRay(Vector2 screenPoint, int viewportWidth, int viewportHeight, Matrix view, Matrix projection)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportWidth), "Viewport dimensions must be positive.");

        var invViewProj = Matrix.Invert(view * projection);
        float ndcX = (2f * screenPoint.X) / viewportWidth - 1f;
        float ndcY = 1f - (2f * screenPoint.Y) / viewportHeight;

        var nearWorld = Unproject(new Vector3(ndcX, ndcY, 0f), invViewProj);
        var farWorld = Unproject(new Vector3(ndcX, ndcY, 1f), invViewProj);
        var dir = farWorld - nearWorld;
        if (dir.LengthSquared() < 1e-10f)
            dir = Vector3.Forward;
        else
            dir.Normalize();

        return new Ray(nearWorld, dir);
    }

    private static Vector3 Unproject(Vector3 ndc, Matrix invViewProj)
    {
        var v = Vector4.Transform(new Vector4(ndc, 1f), invViewProj);
        if (MathF.Abs(v.W) < 1e-8f)
            return new Vector3(v.X, v.Y, v.Z);
        return new Vector3(v.X, v.Y, v.Z) / v.W;
    }

    public static RaycastHit Raycast(JoltPhysicsWorld world, Ray ray, float maxDistance = 1000f)
    {
        ArgumentNullException.ThrowIfNull(world);
        return world.Raycast(ray.Position, ray.Direction, maxDistance);
    }

    public static RaycastHit RayIntersectsAabb(Ray ray, in Aabb box, float maxDistance = 1000f)
    {
        if (maxDistance <= 0f || ray.Direction.LengthSquared() < 1e-10f)
            return RaycastHit.Miss;

        var dir = Vector3.Normalize(ray.Direction);
        var min = box.Min;
        var max = box.Max;

        float tMin = 0f;
        float tMax = maxDistance;
        Vector3 hitNormal = Vector3.Zero;

        for (int axis = 0; axis < 3; axis++)
        {
            float origin = axis == 0 ? ray.Position.X : axis == 1 ? ray.Position.Y : ray.Position.Z;
            float d = axis == 0 ? dir.X : axis == 1 ? dir.Y : dir.Z;
            float bMin = axis == 0 ? min.X : axis == 1 ? min.Y : min.Z;
            float bMax = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;

            if (MathF.Abs(d) < 1e-8f)
            {
                if (origin < bMin || origin > bMax)
                    return RaycastHit.Miss;
            }
            else
            {
                float invD = 1f / d;
                float t1 = (bMin - origin) * invD;
                float t2 = (bMax - origin) * invD;
                var n1 = axis == 0 ? -Vector3.UnitX : axis == 1 ? -Vector3.UnitY : -Vector3.UnitZ;
                if (t1 > t2)
                {
                    (t1, t2) = (t2, t1);
                    n1 = -n1;
                }
                if (t1 > tMin)
                {
                    tMin = t1;
                    hitNormal = n1;
                }
                tMax = MathF.Min(tMax, t2);
                if (tMin > tMax)
                    return RaycastHit.Miss;
            }
        }

        if (hitNormal == Vector3.Zero)
            hitNormal = -dir;

        return new RaycastHit(true, tMin, ray.Position + dir * tMin, hitNormal);
    }

    public static RaycastHit RayIntersectsSphere(Ray ray, Vector3 center, float radius, float maxDistance = 1000f)
    {
        if (radius <= 0f || maxDistance <= 0f || ray.Direction.LengthSquared() < 1e-10f)
            return RaycastHit.Miss;

        var dir = Vector3.Normalize(ray.Direction);
        var oc = ray.Position - center;
        float b = Vector3.Dot(oc, dir);
        float c = Vector3.Dot(oc, oc) - radius * radius;
        float disc = b * b - c;
        if (disc < 0f)
            return RaycastHit.Miss;

        float sqrtDisc = MathF.Sqrt(disc);
        float t = -b - sqrtDisc;
        if (t < 0f) t = -b + sqrtDisc;
        if (t < 0f || t > maxDistance)
            return RaycastHit.Miss;

        var point = ray.Position + dir * t;
        var normal = Vector3.Normalize(point - center);
        return new RaycastHit(true, t, point, normal);
    }

    public static RaycastHit RayIntersectsTriangle(Ray ray, Vector3 a, Vector3 b, Vector3 c, float maxDistance = 1000f)
    {
        if (maxDistance <= 0f || ray.Direction.LengthSquared() < 1e-10f)
            return RaycastHit.Miss;

        var dir = Vector3.Normalize(ray.Direction);
        var e1 = b - a;
        var e2 = c - a;
        var pvec = Vector3.Cross(dir, e2);
        float det = Vector3.Dot(e1, pvec);
        if (MathF.Abs(det) < 1e-8f)
            return RaycastHit.Miss;

        float invDet = 1f / det;
        var tvec = ray.Position - a;
        float u = Vector3.Dot(tvec, pvec) * invDet;
        if (u < 0f || u > 1f)
            return RaycastHit.Miss;

        var qvec = Vector3.Cross(tvec, e1);
        float v = Vector3.Dot(dir, qvec) * invDet;
        if (v < 0f || u + v > 1f)
            return RaycastHit.Miss;

        float t = Vector3.Dot(e2, qvec) * invDet;
        if (t < 0f || t > maxDistance)
            return RaycastHit.Miss;

        var normal = Vector3.Cross(e1, e2);
        if (normal.LengthSquared() > 1e-10f) normal.Normalize();
        if (Vector3.Dot(normal, dir) > 0f) normal = -normal;
        return new RaycastHit(true, t, ray.Position + dir * t, normal);
    }
}
