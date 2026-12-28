using Microsoft.Xna.Framework;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.AI.Navigation;

/// <summary>Walks agents along their <see cref="Path"/> waypoints on the fixed tick.</summary>
public sealed class PathFollowSystem : IVirgoSystem
{
    public PathFollowSystem(bool faceMovementDirection = false) => FaceMovementDirection = faceMovementDirection;

    /// <summary>Writes the current heading into <c>Transform3D.Rotation</c>: Y is yaw and Y = asin(dir.Y) for pitch.</summary>
    public bool FaceMovementDirection { get; set; }

    /// <summary>Number of reached final goals so far (agents that ran out of waypoints this tick).</summary>
    public int CompletedCount { get; private set; }

    public void Initialize(RuntimeHost runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        CompletedCount = 0;
    }

    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        float dt = time.DeltaSeconds;
        if (!float.IsFinite(dt) || dt < 0f) throw new ArgumentOutOfRangeException(nameof(time));

        runtime.World.ForEach<Path, NavAgent, Transform3D>((Entity _, ref Path path, ref NavAgent agent, ref Transform3D transform) =>
        {
            if (!path.IsValid) return;

            bool wasComplete = path.IsComplete;
            float arrival = MathF.Max(0.01f, agent.ArrivalRadius);
            int guard = path.Points.Length + 1;
            while (path.Index < path.Points.Length)
            {
                Vector3 waypoint = path.Points[path.Index];
                Vector3 delta = waypoint - transform.Position;
                float distance = delta.Length();

                if (distance <= arrival)
                {
                    transform.Position = waypoint;
                    path.Index++;
                    if (--guard <= 0) break;
                    continue;
                }

                float step = MathF.Min(distance, MathF.Max(0f, agent.Speed) * dt);
                if (step > 0f)
                {
                    Vector3 direction = delta / distance;
                    transform.Position += direction * step;
                    if (FaceMovementDirection && direction.LengthSquared() > 1e-8f)
                        transform.Rotation = new Vector3(MathF.Asin(Math.Clamp(direction.Y, -1f, 1f)), MathF.Atan2(direction.X, direction.Z), 0f);
                }
                return;
            }

            if (!wasComplete && path.IsComplete) CompletedCount++;
        });
    }
}
