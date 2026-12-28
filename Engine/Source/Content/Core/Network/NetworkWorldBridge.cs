using Virgo.Core.ECS;

namespace Virgo.Core.Network;

/// <summary>Links an ECS entity to the identifier used on the wire.</summary>
public struct NetworkIdentity
{
    public int NetId;
    public bool IsLocalPlayer;
}

/// <summary>Applies snapshots to a <see cref="World"/> and builds snapshots from it.</summary>
public sealed class NetworkWorldBridge
{
    private readonly Dictionary<int, Entity> _entities = [];
    private readonly List<int> _stale = [];

    public NetworkWorldBridge(World world)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
    }

    public World World { get; }

    /// <summary>Number of network entities currently mapped to ECS entities.</summary>
    public int TrackedCount => _entities.Count;

    /// <summary>Removes ECS entities that disappear from incoming snapshots (default true).</summary>
    public bool RemoveMissingEntities { get; set; } = true;

    /// <summary>Raised for every entity created because a snapshot introduced it.</summary>
    public event Action<Entity, NetworkSnapshotEntity>? EntitySpawned;

    /// <summary>Raised for every existing entity whose transform was updated.</summary>
    public event Action<Entity, NetworkSnapshotEntity>? EntityUpdated;

    /// <summary>Returns the ECS entity mapped to a network id, or <see cref="Entity.None"/>.</summary>
    public Entity Resolve(int netId) => _entities.TryGetValue(netId, out var entity) && World.IsAlive(entity) ? entity : Entity.None;

    /// <summary>Applies one authoritative snapshot to the world.</summary>
    public void Apply(NetworkSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var seen = new HashSet<int>(snapshot.Entities.Count);

        foreach (var state in snapshot.Entities)
        {
            if (!seen.Add(state.EntityId)) continue;

            if (_entities.TryGetValue(state.EntityId, out var entity) && World.IsAlive(entity))
            {
                var transform = World.TryGet<Transform3D>(entity, out var existing) ? existing : Transform3D.Identity;
                transform.Position = state.Position;
                World.Set(entity, transform);

                if (World.TryGet<Velocity3D>(entity, out var velocity)) velocity.Value = state.Velocity;
                else velocity = new Velocity3D { Value = state.Velocity };
                World.Set(entity, velocity);

                EntityUpdated?.Invoke(entity, state);
                continue;
            }

            var created = World.Create();
            World.Set(created, Transform3D.FromPosition(state.Position));
            World.Set(created, new Velocity3D { Value = state.Velocity });
            World.Set(created, new NetworkIdentity { NetId = state.EntityId });
            _entities[state.EntityId] = created;
            EntitySpawned?.Invoke(created, state);
        }

        if (!RemoveMissingEntities) return;

        _stale.Clear();
        foreach (var (netId, entity) in _entities)
        {
            if (!seen.Contains(netId) || !World.IsAlive(entity)) _stale.Add(netId);
        }

        foreach (var netId in _stale)
        {
            if (_entities.Remove(netId, out var entity) && World.IsAlive(entity)) World.Destroy(entity);
        }
    }

    /// <summary>Builds a snapshot from every alive entity that carries a <see cref="NetworkIdentity"/>.</summary>
    public NetworkSnapshot BuildSnapshot(long tick)
    {
        var states = new List<NetworkSnapshotEntity>(_entities.Count);
        var buffer = new List<(int NetId, Entity Entity)>(_entities.Count);

        foreach (var (netId, entity) in _entities)
        {
            if (World.IsAlive(entity)) buffer.Add((netId, entity));
        }

        buffer.Sort(static (left, right) => left.NetId.CompareTo(right.NetId));
        foreach (var (netId, entity) in buffer)
        {
            if (!World.TryGet<Transform3D>(entity, out var transform)) continue;
            World.TryGet<Velocity3D>(entity, out var velocity);
            states.Add(new NetworkSnapshotEntity(netId, transform.Position, velocity.Value));
        }

        return new NetworkSnapshot(tick, states);
    }

    /// <summary>Registers an existing entity so it is replicated from now on.</summary>
    public void Track(Entity entity, int netId, bool isLocalPlayer = false)
    {
        if (!World.IsAlive(entity)) throw new InvalidOperationException("Cannot track a dead entity.");
        _entities[netId] = entity;
        World.Set(entity, new NetworkIdentity { NetId = netId, IsLocalPlayer = isLocalPlayer });
    }

    /// <summary>Drops the mapping for one network id without destroying the entity.</summary>
    public bool Untrack(int netId) => _entities.Remove(netId);
}
