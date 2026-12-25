namespace Virgo.Core.State;

public sealed class Store<T> where T : class
{
    private readonly object _gate = new();
    private readonly Queue<T> _pendingChanges = new();
    private T _state;
    private bool _dispatching;

    /// <summary>
    /// Stores immutable state snapshots. The store protects publication and notification order;
    /// it cannot make a mutable T safe after a caller receives it.
    /// </summary>
    public Store(T initial) => _state = initial ?? throw new ArgumentNullException(nameof(initial));
    public T Read() { lock (_gate) return _state; }
    public void Update(Func<T, T> reducer)
    {
        ArgumentNullException.ThrowIfNull(reducer);
        bool drain;
        lock (_gate)
        {
            _state = reducer(_state) ?? throw new InvalidOperationException("A store reducer cannot return null.");
            _pendingChanges.Enqueue(_state);
            drain = !_dispatching;
            if (drain) _dispatching = true;
        }

        if (!drain) return;
        try
        {
            while (true)
            {
                T next;
                lock (_gate)
                {
                    if (_pendingChanges.Count == 0)
                    {
                        _dispatching = false;
                        return;
                    }
                    next = _pendingChanges.Dequeue();
                }
                Changed?.Invoke(next);
            }
        }
        catch
        {
            lock (_gate)
            {
                _pendingChanges.Clear();
                _dispatching = false;
            }
            throw;
        }
    }
    public event Action<T>? Changed;
}
