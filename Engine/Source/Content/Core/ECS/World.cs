using System.Buffers;

namespace Virgo.Core.ECS;

/// <summary>Archetype-like component storage: each component type has dense arrays and entity lookup maps.</summary>
public sealed class World
{
    private readonly List<int> _generations = [];
    private readonly Stack<int> _free = [];
    private readonly Dictionary<Type, IStore> _stores = [];
    private readonly Dictionary<Type, object> _resources = [];

    public int EntityCount { get; private set; }

    /// <summary>Registers a world-scoped singleton (for example the level NavMesh or navigation service).</summary>
    public void SetResource<T>(T resource) where T : class
    {
        ArgumentNullException.ThrowIfNull(resource);
        _resources[typeof(T)] = resource;
    }

    public bool TryGetResource<T>(out T resource) where T : class
    {
        if (_resources.TryGetValue(typeof(T), out var stored) && stored is T typed)
        {
            resource = typed;
            return true;
        }

        resource = null!;
        return false;
    }

    public T? GetResource<T>() where T : class =>
        _resources.TryGetValue(typeof(T), out var stored) ? stored as T : null;

    public bool RemoveResource<T>() where T : class => _resources.Remove(typeof(T));

    public Entity Create()
    {
        int id;
        if (_free.TryPop(out id)) { }
        else { id = _generations.Count; _generations.Add(1); }
        EntityCount++;
        return new Entity(id, _generations[id]);
    }

    public bool IsAlive(Entity entity) => entity.Id >= 0 && entity.Id < _generations.Count
        && _generations[entity.Id] == entity.Generation;

    public void Destroy(Entity entity)
    {
        if (!IsAlive(entity)) return;
        foreach (var store in _stores.Values) store.Remove(entity.Id);
        _generations[entity.Id]++;
        _free.Push(entity.Id);
        EntityCount--;
    }

    public void Clear()
    {
        for (var id = 0; id < _generations.Count; id++)
        {
            var entity = new Entity(id, _generations[id]);
            if (IsAlive(entity)) Destroy(entity);
        }
    }

    public void Set<T>(Entity entity, T component) where T : struct
    {
        EnsureAlive(entity);
        Store<T>().Set(entity.Id, component);
    }

    public bool Remove<T>(Entity entity) where T : struct => IsAlive(entity) && Store<T>().Remove(entity.Id);

    public bool Has<T>(Entity entity) where T : struct => IsAlive(entity) && Store<T>().TryGet(entity.Id, out _);

    public ref T GetRef<T>(Entity entity) where T : struct
    {
        EnsureAlive(entity);
        return ref Store<T>().GetRef(entity.Id);
    }

    public bool TryGet<T>(Entity entity, out T component) where T : struct
    {
        if (IsAlive(entity)) return Store<T>().TryGet(entity.Id, out component);
        component = default;
        return false;
    }

    public void ForEach<T1>(ComponentAction<T1> action) where T1 : struct
    {
        ArgumentNullException.ThrowIfNull(action);
        var a = Store<T1>();
        var count = a.Count;
        if (count == 0) return;

        var snapshot = ArrayPool<int>.Shared.Rent(count);
        try
        {
            a.CopyEntitiesTo(snapshot, count);
            for (var i = 0; i < count; i++)
            {
                var id = snapshot[i];
                if (!a.TryGet(id, out var first)) continue;
                var entity = new Entity(id, _generations[id]);
                action(entity, ref first);
                if (IsAlive(entity) && a.TryGet(id, out _))
                    a.Set(id, first);
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(snapshot);
        }
    }

    /// <summary>Iterates the smaller store and probes the other; dense iteration keeps cache misses down.</summary>
    public void ForEach<T1, T2>(ComponentAction<T1, T2> action)
        where T1 : struct where T2 : struct
    {
        ArgumentNullException.ThrowIfNull(action);
        var a = Store<T1>(); var b = Store<T2>();
        if (a.Count <= b.Count)
            ForEachTwo(a, b, action);
        else
            ForEachTwo(b, a, (Entity e, ref T2 second, ref T1 first) => action(e, ref first, ref second));
    }

    private void ForEachTwo<TPrimary, TSecondary>(
        ComponentStore<TPrimary> primary,
        ComponentStore<TSecondary> secondary,
        ComponentAction<TPrimary, TSecondary> action)
        where TPrimary : struct where TSecondary : struct
    {
        var count = primary.Count;
        if (count == 0) return;

        var snapshot = ArrayPool<int>.Shared.Rent(count);
        try
        {
            primary.CopyEntitiesTo(snapshot, count);
            for (var i = 0; i < count; i++)
            {
                var id = snapshot[i];
                if (!primary.TryGet(id, out var first) || !secondary.TryGet(id, out var second)) continue;
                var entity = new Entity(id, _generations[id]);
                action(entity, ref first, ref second);
                if (IsAlive(entity))
                {
                    if (primary.TryGet(id, out _)) primary.Set(id, first);
                    if (secondary.TryGet(id, out _)) secondary.Set(id, second);
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(snapshot);
        }
    }

    /// <summary>Iterates the smallest of three stores and probes the remaining two.</summary>
    public void ForEach<T1, T2, T3>(ComponentAction<T1, T2, T3> action)
        where T1 : struct where T2 : struct where T3 : struct
    {
        ArgumentNullException.ThrowIfNull(action);
        var a = Store<T1>(); var b = Store<T2>(); var c = Store<T3>();
        if (a.Count <= b.Count && a.Count <= c.Count)
            ForEachThree(a, b, c, action);
        else if (b.Count <= c.Count)
            ForEachThree(b, a, c, (Entity e, ref T2 second, ref T1 first, ref T3 third) => action(e, ref first, ref second, ref third));
        else
            ForEachThree(c, a, b, (Entity e, ref T3 third, ref T1 first, ref T2 second) => action(e, ref first, ref second, ref third));
    }

    private void ForEachThree<TPrimary, TOtherA, TOtherB>(
        ComponentStore<TPrimary> primary,
        ComponentStore<TOtherA> otherA,
        ComponentStore<TOtherB> otherB,
        ComponentAction<TPrimary, TOtherA, TOtherB> action)
        where TPrimary : struct where TOtherA : struct where TOtherB : struct
    {
        var count = primary.Count;
        if (count == 0) return;

        var snapshot = ArrayPool<int>.Shared.Rent(count);
        try
        {
            primary.CopyEntitiesTo(snapshot, count);
            for (var i = 0; i < count; i++)
            {
                var id = snapshot[i];
                if (!primary.TryGet(id, out var first) ||
                    !otherA.TryGet(id, out var second) ||
                    !otherB.TryGet(id, out var third))
                {
                    continue;
                }
                var entity = new Entity(id, _generations[id]);
                action(entity, ref first, ref second, ref third);
                if (IsAlive(entity))
                {
                    if (primary.TryGet(id, out _)) primary.Set(id, first);
                    if (otherA.TryGet(id, out _)) otherA.Set(id, second);
                    if (otherB.TryGet(id, out _)) otherB.Set(id, third);
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(snapshot);
        }
    }

    private void EnsureAlive(Entity entity) { if (!IsAlive(entity)) throw new InvalidOperationException("Entity is not alive."); }
    private ComponentStore<T> Store<T>() where T : struct
    {
        if (!_stores.TryGetValue(typeof(T), out var store)) _stores[typeof(T)] = store = new ComponentStore<T>();
        return (ComponentStore<T>)store;
    }

    private interface IStore { int Count { get; } bool Remove(int id); }
    private sealed class ComponentStore<T> : IStore where T : struct
    {
        private T[] _values = new T[16];
        private int[] _entities = new int[16];
        private int[] _sparse = new int[32];
        private int _count;
        public int Count => _count;
        public void CopyEntitiesTo(int[] destination, int count) => Array.Copy(_entities, destination, count);
        public void Set(int id, T value)
        {
            EnsureSparse(id);
            var slot = _sparse[id] - 1;
            if (slot >= 0 && slot < _count && _entities[slot] == id) { _values[slot] = value; return; }
            EnsureCapacity(); _sparse[id] = ++_count; _entities[_count - 1] = id; _values[_count - 1] = value;
        }
        public ref T GetRef(int id)
        {
            var slot = id >= 0 && id < _sparse.Length ? _sparse[id] - 1 : -1;
            if (slot >= 0 && slot < _count && _entities[slot] == id)
                return ref _values[slot];
            throw new KeyNotFoundException($"Component {typeof(T).Name} is not attached to entity {id}.");
        }
        public bool TryGet(int id, out T value) { var slot = id >= 0 && id < _sparse.Length ? _sparse[id] - 1 : -1; if (slot >= 0 && slot < _count && _entities[slot] == id) { value = _values[slot]; return true; } value = default; return false; }
        public bool TryGetRef(int id, out T value) => TryGet(id, out value);
        public bool Remove(int id)
        {
            if (!TryGet(id, out _)) return false;
            var index = _sparse[id] - 1; var last = --_count;
            if (index != last) { var moved = _entities[last]; _entities[index] = moved; _values[index] = _values[last]; _sparse[moved] = index + 1; }
            _sparse[id] = 0; _values[last] = default; _entities[last] = 0; return true;
        }
        private void EnsureSparse(int id) { if (id < _sparse.Length) return; Array.Resize(ref _sparse, Math.Max(id + 1, _sparse.Length * 2)); }
        private void EnsureCapacity()
        {
            var needed = _count + 1; if (needed <= _values.Length) return;
            Array.Resize(ref _values, _values.Length * 2); Array.Resize(ref _entities, _entities.Length * 2);
        }
    }
}

public delegate void ComponentAction<T1>(Entity entity, ref T1 first)
    where T1 : struct;

public delegate void ComponentAction<T1, T2>(Entity entity, ref T1 first, ref T2 second)
    where T1 : struct where T2 : struct;

public delegate void ComponentAction<T1, T2, T3>(Entity entity, ref T1 first, ref T2 second, ref T3 third)
    where T1 : struct where T2 : struct where T3 : struct;
