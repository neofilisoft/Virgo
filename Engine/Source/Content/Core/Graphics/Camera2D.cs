using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Virgo.Core.Graphics;

/// <summary>2D orthographic camera with smooth follow, zoom clamping, and coordinate conversion.</summary>
public sealed class Camera2D
{
    private float _zoom = 1f;

    public Vector2 Position { get; set; }
    public float Rotation { get; set; }
    public float MinZoom { get; set; } = 0.25f;
    public float MaxZoom { get; set; } = 8f;

    public float Zoom
    {
        get => _zoom;
        set
        {
            if (!float.IsFinite(value) || value <= 0f)
                throw new ArgumentOutOfRangeException(nameof(value), "Zoom must be finite and positive.");
            _zoom = MathHelper.Clamp(value, MinZoom, MaxZoom);
        }
    }

    public Matrix GetViewMatrix(Viewport viewport)
    {
        var origin = new Vector3(viewport.Width * 0.5f, viewport.Height * 0.5f, 0f);
        return Matrix.CreateTranslation(-Position.X, -Position.Y, 0f) *
               Matrix.CreateRotationZ(Rotation) *
               Matrix.CreateScale(_zoom, _zoom, 1f) *
               Matrix.CreateTranslation(origin);
    }

    public void Follow(Vector2 target, float responsiveness, float deltaSeconds)
    {
        if (responsiveness <= 0f || deltaSeconds <= 0f)
        {
            Position = target;
            return;
        }
        float alpha = 1f - MathF.Exp(-responsiveness * deltaSeconds);
        Position = Vector2.Lerp(Position, target, MathHelper.Clamp(alpha, 0f, 1f));
    }

    public Vector2 ScreenToWorld(Vector2 screenPosition, Viewport viewport)
    {
        var inv = Matrix.Invert(GetViewMatrix(viewport));
        return Vector2.Transform(screenPosition, inv);
    }

    public Vector2 WorldToScreen(Vector2 worldPosition, Viewport viewport)
    {
        return Vector2.Transform(worldPosition, GetViewMatrix(viewport));
    }
}
