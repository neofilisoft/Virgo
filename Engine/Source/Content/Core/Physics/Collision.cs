using Microsoft.Xna.Framework;

namespace Virgo.Core.Physics;

public readonly record struct Aabb(Vector3 Center, Vector3 HalfExtents)
{
    public Vector3 Min => Center - HalfExtents;
    public Vector3 Max => Center + HalfExtents;

    public bool Intersects(in Aabb other) =>
        MathF.Abs(Center.X - other.Center.X) <= HalfExtents.X + other.HalfExtents.X &&
        MathF.Abs(Center.Y - other.Center.Y) <= HalfExtents.Y + other.HalfExtents.Y &&
        MathF.Abs(Center.Z - other.Center.Z) <= HalfExtents.Z + other.HalfExtents.Z;

    public Vector3 Penetration(in Aabb other)
    {
        if (!Intersects(other)) return Vector3.Zero;
        var d = other.Center - Center;
        return new Vector3(
            MathF.CopySign(HalfExtents.X + other.HalfExtents.X - MathF.Abs(d.X), d.X),
            MathF.CopySign(HalfExtents.Y + other.HalfExtents.Y - MathF.Abs(d.Y), d.Y),
            MathF.CopySign(HalfExtents.Z + other.HalfExtents.Z - MathF.Abs(d.Z), d.Z));
    }
}

public static class PhysicsMath
{
    public static Vector3 IntegratePosition(Vector3 position, Vector3 velocity, float dt) => position + velocity * dt;
    public static Vector3 IntegrateVelocity(Vector3 velocity, Vector3 acceleration, float dt) => velocity + acceleration * dt;
    public static Vector3 Reflect(Vector3 velocity, Vector3 normal, float restitution)
    {
        normal = Vector3.Normalize(normal);
        return velocity - (1f + Math.Clamp(restitution, 0, 1)) * Vector3.Dot(velocity, normal) * normal;
    }
}
