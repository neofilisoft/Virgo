using Microsoft.Xna.Framework;
using Virgo.AI.Navigation;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.AI.NPC;

/// <summary>ECS component for NavMesh-driven autonomous agents.</summary>
public struct AIAgent
{
    public NPCGoal Goal;
    public float Speed;
    public float SightRadius;
    public float ArrivalRadius;
    public float RepathIntervalSeconds;
    public float RepathTimer;
    public Entity TargetEntity;
    public Vector3 HomePosition;
    public Vector3 PatrolTarget;
    public bool HasActivePath;

    public static AIAgent Default => new()
    {
        Goal = NPCGoal.Idle,
        Speed = 3f,
        SightRadius = 12f,
        ArrivalRadius = 0.25f,
        RepathIntervalSeconds = 0.5f
    };
}

/// <summary>Synchronizes ECS AIAgent entities with NavMesh pathfinding on the RuntimeHost fixed tick.</summary>
public sealed class AIAgentSystem : IVirgoSystem
{
    private readonly Dictionary<Entity, List<Vector3>> _paths = [];
    private readonly Dictionary<Entity, int> _waypointIndices = [];
    private readonly List<Entity> _stale = [];

    public NavMesh? NavMesh { get; set; }
    public INavigationService? Navigation { get; set; }

    /// <summary>Pulls the navmesh from <see cref="World"/> resources when it was not assigned directly.</summary>
    public bool ResolveFromWorld { get; set; } = true;

    public AIAgentSystem(NavMesh? navMesh = null, INavigationService? navigation = null)
    {
        NavMesh = navMesh;
        Navigation = navigation;
    }

    public void Initialize(RuntimeHost runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _paths.Clear();
        _waypointIndices.Clear();
        _stale.Clear();
    }

    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        float dt = time.DeltaSeconds;
        var world = runtime.World;
        if (ResolveFromWorld)
        {
            Navigation ??= world.GetResource<INavigationService>();
            NavMesh ??= world.GetResource<NavMesh>();
        }

        world.ForEach<AIAgent, Transform3D>((Entity entity, ref AIAgent agent, ref Transform3D transform) =>
        {
            agent.RepathTimer -= dt;

            if (agent.Goal == NPCGoal.Idle)
            {
                agent.HasActivePath = false;
                return;
            }

            Vector3? desiredTarget = ResolveDesiredTarget(world, ref agent, transform.Position);
            if (desiredTarget is null)
            {
                agent.HasActivePath = false;
                return;
            }

            if (agent.RepathTimer <= 0f || !_paths.ContainsKey(entity))
            {
                agent.RepathTimer = MathF.Max(0.1f, agent.RepathIntervalSeconds);
                ComputePath(entity, transform.Position, desiredTarget.Value, ref agent);
            }

            if (!_paths.TryGetValue(entity, out var route) || route.Count == 0)
            {
                agent.HasActivePath = false;
                return;
            }

            int wpIndex = _waypointIndices.GetValueOrDefault(entity, 0);
            if (wpIndex >= route.Count)
            {
                agent.HasActivePath = false;
                return;
            }

            Vector3 waypoint = route[wpIndex];
            Vector3 delta = waypoint - transform.Position;
            float dist = delta.Length();
            float arrival = MathF.Max(0.05f, agent.ArrivalRadius);

            if (dist <= arrival)
            {
                transform.Position = waypoint;
                wpIndex++;
                _waypointIndices[entity] = wpIndex;
                agent.HasActivePath = wpIndex < route.Count;
            }
            else if (dist > 0f)
            {
                float step = MathF.Min(dist, MathF.Max(0f, agent.Speed) * dt);
                transform.Position += Vector3.Normalize(delta) * step;
                agent.HasActivePath = true;
            }
        });

        _stale.Clear();
        foreach (var entity in _paths.Keys)
        {
            if (!world.IsAlive(entity) || !world.TryGet<AIAgent>(entity, out _))
                _stale.Add(entity);
        }
        foreach (var entity in _stale)
        {
            _paths.Remove(entity);
            _waypointIndices.Remove(entity);
        }
    }

    public IReadOnlyList<Vector3> GetPath(Entity entity) =>
        _paths.TryGetValue(entity, out var route) ? route : Array.Empty<Vector3>();

    private Vector3? ResolveDesiredTarget(World world, ref AIAgent agent, Vector3 selfPos)
    {
        switch (agent.Goal)
        {
            case NPCGoal.Patrol:
                if (Vector3.Distance(selfPos, agent.PatrolTarget) <= MathF.Max(0.1f, agent.ArrivalRadius))
                {
                    (agent.PatrolTarget, agent.HomePosition) = (agent.HomePosition, agent.PatrolTarget);
                }
                return agent.PatrolTarget;

            case NPCGoal.Follow:
                if (!world.IsAlive(agent.TargetEntity) || !world.TryGet<Transform3D>(agent.TargetEntity, out var followT))
                    return null;
                if (agent.SightRadius > 0f && Vector3.Distance(selfPos, followT.Position) > agent.SightRadius)
                    return null;
                return followT.Position;

            case NPCGoal.Flee:
                if (!world.IsAlive(agent.TargetEntity) || !world.TryGet<Transform3D>(agent.TargetEntity, out var threatT))
                    return null;
                var away = selfPos - threatT.Position;
                if (away.LengthSquared() < 1e-6f) away = Vector3.UnitX;
                return selfPos + Vector3.Normalize(away) * MathF.Max(2f, agent.SightRadius * 0.5f);

            case NPCGoal.Investigate:
                return agent.PatrolTarget;

            default:
                return null;
        }
    }

    private void ComputePath(Entity entity, Vector3 start, Vector3 goal, ref AIAgent agent)
    {
        if (Navigation is { HasNavMesh: true } && Navigation.TryFindPath(start, goal, out var dotRoute) && dotRoute.Count > 0)
        {
            _paths[entity] = [.. dotRoute];
            _waypointIndices[entity] = dotRoute.Count > 1 ? 1 : 0;
            agent.HasActivePath = true;
            return;
        }

        if (NavMesh is not null)
        {
            var navPath = NavMesh.FindPath(start, goal);
            if (navPath.Count > 0)
            {
                _paths[entity] = [.. navPath];
                _waypointIndices[entity] = navPath.Count > 1 ? 1 : 0;
                agent.HasActivePath = true;
                return;
            }
        }

        _paths[entity] = [start, goal];
        _waypointIndices[entity] = 1;
        agent.HasActivePath = true;
    }
}
