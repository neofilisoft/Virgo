namespace Virgo.Core.ECS;

/// <summary>Archetype-like component storage: each component type has dense arrays and entity lookup maps.</summary>
public sealed class World
{
    private readonly List<int> _generations = [];
    private readonly Stack<int> _free = [];
    private readonly Dictionary<Type, IStore> _stores = [];

    public int EntityCount { get; private set; }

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
        for (var i = 0; i < a.Count; i++)
        {
            var id = a.EntityAt(i);
            var first = a.ValueAt(i);
            action(new Entity(id, _generations[id]), ref first);
            a.Set(id, first);
        }
    }

    /// <summary>Iterates the smaller store and probes the other; dense iteration keeps cache misses down.</summary>
    public void ForEach<T1, T2>(ComponentAction<T1, T2> action)
        where T1 : struct where T2 : struct
    {
        ArgumentNullException.ThrowIfNull(action);
        var a = Store<T1>(); var b = Store<T2>();
        if (a.Count <= b.Count)
        {
            for (var i = 0; i < a.Count; i++)
            {
                var id = a.EntityAt(i); if (!b.TryGetRef(id, out var second)) continue;
                var first = a.ValueAt(i); action(new Entity(id, _generations[id]), ref first, ref second); a.Set(id, first); b.Set(id, second);
            }
        }
        else
        {
            for (var i = 0; i < b.Count; i++)
            {
                var id = b.EntityAt(i); if (!a.TryGetRef(id, out var first)) continue;
                var second = b.ValueAt(i); action(new Entity(id, _generations[id]), ref first, ref second); a.Set(id, first); b.Set(id, second);
            }
        }
    }

    /// <summary>Iterates the smallest of three stores and probes the remaining two.</summary>
    public void ForEach<T1, T2, T3>(ComponentAction<T1, T2, T3> action)
        where T1 : struct where T2 : struct where T3 : struct
    {
        ArgumentNullException.ThrowIfNull(action);
        var a = Store<T1>(); var b = Store<T2>(); var c = Store<T3>();
        if (a.Count <= b.Count && a.Count <= c.Count)
        {
            for (var i = 0; i < a.Count; i++)
            {
                var id = a.EntityAt(i);
                if (!b.TryGet(id, out var second) || !c.TryGet(id, out var third)) continue;
                var first = a.ValueAt(i);
                action(new Entity(id, _generations[id]), ref first, ref second, ref third);
                a.Set(id, first); b.Set(id, second); c.Set(id, third);
            }
        }
        else if (b.Count <= c.Count)
        {
            for (var i = 0; i < b.Count; i++)
            {
                var id = b.EntityAt(i);
                if (!a.TryGet(id, out var first) || !c.TryGet(id, out var third)) continue;
                var second = b.ValueAt(i);
                action(new Entity(id, _generations[id]), ref first, ref second, ref third);
                a.Set(id, first); b.Set(id, second); c.Set(id, third);
            }
        }
        else
        {
            for (var i = 0; i < c.Count; i++)
            {
                var id = c.EntityAt(i);
                if (!a.TryGet(id, out var first) || !b.TryGet(id, out var second)) continue;
                var third = c.ValueAt(i);
                action(new Entity(id, _generations[id]), ref first, ref second, ref third);
                a.Set(id, first); b.Set(id, second); c.Set(id, third);
            }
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
        public int EntityAt(int index) => _entities[index];
        public T ValueAt(int index) => _values[index];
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
