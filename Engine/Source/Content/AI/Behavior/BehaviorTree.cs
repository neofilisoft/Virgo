using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.AI.Behavior;

public enum BehaviorStatus
{
    Success,
    Failure,
    Running
}

public sealed class BehaviorContext
{
    public RuntimeHost Runtime { get; }
    public Entity Entity { get; }
    public float DeltaSeconds { get; internal set; }
    public Dictionary<string, object?> Blackboard { get; } = new(StringComparer.Ordinal);

    public BehaviorContext(RuntimeHost runtime, Entity entity)
    {
        Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        Entity = entity;
    }

    public T GetBlackboard<T>(string key, T fallback = default!) =>
        Blackboard.TryGetValue(key, out var value) && value is T typed ? typed : fallback;

    public void SetBlackboard<T>(string key, T value) => Blackboard[key] = value;
}

public interface IBehaviorNode
{
    BehaviorStatus Tick(BehaviorContext context);
}

public sealed class SequenceNode(params IBehaviorNode[] children) : IBehaviorNode
{
    private readonly IBehaviorNode[] _children = children ?? throw new ArgumentNullException(nameof(children));
    private int _activeIndex;

    public BehaviorStatus Tick(BehaviorContext context)
    {
        while (_activeIndex < _children.Length)
        {
            var status = _children[_activeIndex].Tick(context);
            if (status == BehaviorStatus.Running) return BehaviorStatus.Running;
            if (status == BehaviorStatus.Failure)
            {
                _activeIndex = 0;
                return BehaviorStatus.Failure;
            }
            _activeIndex++;
        }
        _activeIndex = 0;
        return BehaviorStatus.Success;
    }
}

public sealed class SelectorNode(params IBehaviorNode[] children) : IBehaviorNode
{
    private readonly IBehaviorNode[] _children = children ?? throw new ArgumentNullException(nameof(children));
    private int _activeIndex;

    public BehaviorStatus Tick(BehaviorContext context)
    {
        while (_activeIndex < _children.Length)
        {
            var status = _children[_activeIndex].Tick(context);
            if (status == BehaviorStatus.Running) return BehaviorStatus.Running;
            if (status == BehaviorStatus.Success)
            {
                _activeIndex = 0;
                return BehaviorStatus.Success;
            }
            _activeIndex++;
        }
        _activeIndex = 0;
        return BehaviorStatus.Failure;
    }
}

public sealed class InverterNode(IBehaviorNode child) : IBehaviorNode
{
    private readonly IBehaviorNode _child = child ?? throw new ArgumentNullException(nameof(child));

    public BehaviorStatus Tick(BehaviorContext context) => _child.Tick(context) switch
    {
        BehaviorStatus.Success => BehaviorStatus.Failure,
        BehaviorStatus.Failure => BehaviorStatus.Success,
        _ => BehaviorStatus.Running
    };
}

public sealed class CooldownNode(float cooldownSeconds, IBehaviorNode child) : IBehaviorNode
{
    private readonly float _cooldownSeconds = cooldownSeconds > 0f ? cooldownSeconds : throw new ArgumentOutOfRangeException(nameof(cooldownSeconds));
    private readonly IBehaviorNode _child = child ?? throw new ArgumentNullException(nameof(child));
    private float _remaining;

    public BehaviorStatus Tick(BehaviorContext context)
    {
        if (_remaining > 0f)
        {
            _remaining = MathF.Max(0f, _remaining - context.DeltaSeconds);
            return BehaviorStatus.Failure;
        }
        var result = _child.Tick(context);
        if (result != BehaviorStatus.Running)
            _remaining = _cooldownSeconds;
        return result;
    }
}

public sealed class ConditionNode(Func<BehaviorContext, bool> predicate) : IBehaviorNode
{
    private readonly Func<BehaviorContext, bool> _predicate = predicate ?? throw new ArgumentNullException(nameof(predicate));
    public BehaviorStatus Tick(BehaviorContext context) => _predicate(context) ? BehaviorStatus.Success : BehaviorStatus.Failure;
}

public sealed class ActionNode(Func<BehaviorContext, BehaviorStatus> action) : IBehaviorNode
{
    private readonly Func<BehaviorContext, BehaviorStatus> _action = action ?? throw new ArgumentNullException(nameof(action));
    public BehaviorStatus Tick(BehaviorContext context) => _action(context);
}

public sealed class BehaviorTree(IBehaviorNode root)
{
    public IBehaviorNode Root { get; } = root ?? throw new ArgumentNullException(nameof(root));
    public BehaviorStatus LastStatus { get; private set; }

    public BehaviorStatus Tick(BehaviorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        LastStatus = Root.Tick(context);
        return LastStatus;
    }
}

/// <summary>Runs attached BehaviorTrees for alive ECS entities on the RuntimeHost fixed tick.</summary>
public sealed class BehaviorTreeSystem : IVirgoSystem
{
    private readonly List<(Entity Entity, BehaviorTree Tree, BehaviorContext Context)> _entries = [];
    private RuntimeHost? _runtime;

    public void Initialize(RuntimeHost runtime)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _entries.Clear();
    }

    public BehaviorContext Attach(Entity entity, BehaviorTree tree)
    {
        if (_runtime is null) throw new InvalidOperationException("BehaviorTreeSystem must be initialized before attaching trees.");
        if (!_runtime.World.IsAlive(entity)) throw new InvalidOperationException("Target entity must be alive.");
        ArgumentNullException.ThrowIfNull(tree);
        var context = new BehaviorContext(_runtime, entity);
        _entries.Add((entity, tree, context));
        return context;
    }

    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (!runtime.World.IsAlive(entry.Entity))
            {
                _entries.RemoveAt(i);
                continue;
            }
            entry.Context.DeltaSeconds = time.DeltaSeconds;
            entry.Tree.Tick(entry.Context);
        }
    }
}
