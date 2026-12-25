namespace Virgo.Core.State;

public interface IState<TState> where TState : notnull
{
    void OnEnter(TState? previous);
    void OnUpdate(float deltaSeconds);
    void OnExit(TState next);
}

/// <summary>Generic finite state machine with transition rules and timed state tracking.</summary>
public sealed class StateMachine<TState> where TState : notnull
{
    private readonly Dictionary<TState, StateCallbacks> _callbacks = [];
    private readonly List<Transition> _transitions = [];
    private readonly List<Transition> _anyTransitions = [];
    private readonly IEqualityComparer<TState> _comparer;

    public TState CurrentState { get; private set; }
    public TState? PreviousState { get; private set; }
    public float TimeInState { get; private set; }

    public event Action<TState?, TState>? StateChanged;

    public StateMachine(TState initialState, IEqualityComparer<TState>? comparer = null)
    {
        _comparer = comparer ?? EqualityComparer<TState>.Default;
        CurrentState = initialState;
    }

    public StateMachine<TState> Configure(
        TState state,
        Action<TState?>? onEnter = null,
        Action<float>? onUpdate = null,
        Action<TState>? onExit = null)
    {
        _callbacks[state] = new StateCallbacks(onEnter, onUpdate, onExit);
        return this;
    }

    public StateMachine<TState> Configure(TState state, IState<TState> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Configure(state, handler.OnEnter, handler.OnUpdate, handler.OnExit);
    }

    public StateMachine<TState> AddTransition(TState from, TState to, Func<bool> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        _transitions.Add(new Transition(from, to, condition));
        return this;
    }

    public StateMachine<TState> AddAnyTransition(TState to, Func<bool> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        _anyTransitions.Add(new Transition(default!, to, condition));
        return this;
    }

    public void ChangeState(TState nextState)
    {
        if (_comparer.Equals(CurrentState, nextState))
            return;

        if (_callbacks.TryGetValue(CurrentState, out var currentCallbacks))
            currentCallbacks.OnExit?.Invoke(nextState);

        PreviousState = CurrentState;
        CurrentState = nextState;
        TimeInState = 0f;

        if (_callbacks.TryGetValue(CurrentState, out var nextCallbacks))
            nextCallbacks.OnEnter?.Invoke(PreviousState);

        StateChanged?.Invoke(PreviousState, CurrentState);
    }

    public void Update(float deltaSeconds)
    {
        if (deltaSeconds < 0f || !float.IsFinite(deltaSeconds))
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));

        bool transitioned = false;
        foreach (var t in _anyTransitions)
        {
            if (!_comparer.Equals(CurrentState, t.To) && t.Condition())
            {
                ChangeState(t.To);
                transitioned = true;
                break;
            }
        }

        if (!transitioned)
        {
            foreach (var t in _transitions)
            {
                if (_comparer.Equals(CurrentState, t.From) && t.Condition())
                {
                    ChangeState(t.To);
                    break;
                }
            }
        }

        TimeInState += deltaSeconds;
        if (_callbacks.TryGetValue(CurrentState, out var callbacks))
            callbacks.OnUpdate?.Invoke(deltaSeconds);
    }

    private sealed record StateCallbacks(Action<TState?>? OnEnter, Action<float>? OnUpdate, Action<TState>? OnExit);
    private sealed record Transition(TState From, TState To, Func<bool> Condition);
}
