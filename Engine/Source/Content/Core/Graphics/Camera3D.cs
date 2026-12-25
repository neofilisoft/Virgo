using Microsoft.Xna.Framework;

namespace Virgo.Core.Graphics;

public enum CameraMode3D { FirstPerson, ThirdPerson, TopDown }

/// <summary>Game-facing 3D camera rig supporting FPS, TPS and top-down views.</summary>
public sealed class Camera3D
{
    public CameraMode3D Mode { get; set; } = CameraMode3D.ThirdPerson;
    public Vector3 Target { get; set; }
    public Vector3 Position { get; set; } = new(0, 3, 8);
    public Vector3 Up { get; set; } = Vector3.Up;
    public float Yaw { get; private set; }
    public float Pitch { get; private set; } = -0.2f;
    public float Distance { get; private set; } = 8f;
    public float FieldOfView { get; set; } = MathHelper.PiOver4;
    public float NearPlane { get; set; } = 0.1f;
    public float FarPlane { get; set; } = 2000f;
    public float TopDownHeight { get; set; } = 24f;

    public void Orbit(float yawDelta, float pitchDelta)
    {
        if (!float.IsFinite(yawDelta) || !float.IsFinite(pitchDelta)) throw new ArgumentOutOfRangeException(nameof(yawDelta));
        Yaw = MathHelper.WrapAngle(Yaw + yawDelta);
        Pitch = MathHelper.Clamp(Pitch + pitchDelta, -1.5f, 1.5f);
    }

    public void Zoom(float amount)
    {
        if (!float.IsFinite(amount)) throw new ArgumentOutOfRangeException(nameof(amount));
        Distance = MathHelper.Clamp(Distance + amount, 0.25f, 500f);
    }

    public Matrix CreateView()
    {
        Validate();
        var forward = new Vector3(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), -MathF.Cos(Yaw) * MathF.Cos(Pitch));
        switch (Mode)
        {
            case CameraMode3D.FirstPerson:
                return Matrix.CreateLookAt(Position, Position + forward, Up);
            case CameraMode3D.ThirdPerson:
                var eye = Target - forward * Distance;
                return Matrix.CreateLookAt(eye, Target, Up);
            case CameraMode3D.TopDown:
                return Matrix.CreateLookAt(Target + Vector3.Up * TopDownHeight, Target, Vector3.Forward);
            default:
                throw new ArgumentOutOfRangeException(nameof(Mode));
        }
    }

    public Matrix CreateProjection(float aspectRatio)
    {
        Validate();
        if (!float.IsFinite(aspectRatio) || aspectRatio <= 0) throw new ArgumentOutOfRangeException(nameof(aspectRatio));
        return Mode == CameraMode3D.TopDown
            ? Matrix.CreateOrthographic(TopDownHeight * aspectRatio, TopDownHeight, NearPlane, FarPlane)
            : Matrix.CreatePerspectiveFieldOfView(FieldOfView, aspectRatio, NearPlane, FarPlane);
    }

    private void Validate()
    {
        if (!IsFinite(Target) || !IsFinite(Position) || !IsFinite(Up) || Up.LengthSquared() < 1e-8f ||
            !float.IsFinite(Distance) || Distance <= 0 || !float.IsFinite(FieldOfView) || FieldOfView is <= 0 or >= MathHelper.Pi ||
            !float.IsFinite(NearPlane) || !float.IsFinite(FarPlane) || NearPlane <= 0 || FarPlane <= NearPlane ||
            !float.IsFinite(TopDownHeight) || TopDownHeight <= 0)
            throw new InvalidOperationException("Camera configuration contains invalid values.");
    }

    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
