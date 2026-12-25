using Microsoft.Xna.Framework;

namespace Virgo.Core.ECS;

public struct Transform3D
{
    public Vector3 Position;
    public Vector3 Rotation;
    public Vector3 Scale;

    public static Transform3D Identity => new()
    {
        Position = Vector3.Zero,
        Rotation = Vector3.Zero,
        Scale = Vector3.One
    };

    public static Transform3D FromPosition(Vector3 position) => new()
    {
        Position = position,
        Rotation = Vector3.Zero,
        Scale = Vector3.One
    };
}

public struct Transform2D
{
    public Vector2 Position;
    public float Rotation;
    public Vector2 Scale;

    public static Transform2D Identity => new()
    {
        Position = Vector2.Zero,
        Rotation = 0f,
        Scale = Vector2.One
    };

    public static Transform2D FromPosition(Vector2 position) => new()
    {
        Position = position,
        Rotation = 0f,
        Scale = Vector2.One
    };
}

public struct Velocity2D { public Vector2 Value; }
public struct Velocity3D { public Vector3 Value; }
public struct Sprite2D { public Color Tint; public int Layer; }
public struct Mesh3D { public Color Tint; public int MeshId; }
