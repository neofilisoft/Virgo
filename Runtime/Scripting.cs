using System.Diagnostics;
using Virgo.Core.ECS;

namespace Virgo.Runtime;

[Flags]
public enum ScriptCapability
{
    None = 0,
    ReadComponents = 1,
    WriteComponents = 2,
    CreateEntities = 4,
    DestroyEntities = 8
}

/// <summary>Limits which engine services a managed gameplay script can access through ScriptContext.</summary>
public sealed record ScriptSandboxPolicy(ScriptCapability Capabilities, TimeSpan CallbackBudget)
{
    public static ScriptSandboxPolicy Gameplay { get; } = new(
        ScriptCapability.ReadComponents | ScriptCapability.WriteComponents,
        TimeSpan.FromMilliseconds(8));

    public static ScriptSandboxPolicy TrustedGameplay { get; } = new(
        ScriptCapability.ReadComponents | ScriptCapability.WriteComponents |
        ScriptCapability.CreateEntities | ScriptCapability.DestroyEntities,
        TimeSpan.FromMilliseconds(16));

    public ScriptSandboxPolicy Validate()
    {
        if (CallbackBudget <= TimeSpan.Zero || CallbackBudget > TimeSpan.FromSeconds(1))
            throw new ArgumentOutOfRangeException(nameof(CallbackBudget), "Script callback budget must be between zero and one second.");
        const ScriptCapability all = ScriptCapability.ReadComponents | ScriptCapability.WriteComponents |
                                     ScriptCapability.CreateEntities | ScriptCapability.DestroyEntities;
        if ((Capabilities & ~all) != 0) throw new ArgumentOutOfRangeException(nameof(Capabilities));
        return this;
    }
}

/// <summary>Capability checked view of ECS provided to managed gameplay scripts.</summary>
public sealed class ScriptWorldAccess
{
    private readonly World _world;
    private readonly ScriptCapability _capabilities;
    internal ScriptWorldAccess(World world, ScriptCapability capabilities) { _world = world; _capabilities = capabilities; }
    public bool IsAlive(Entity entity) { Require(ScriptCapability.ReadComponents); return _world.IsAlive(entity); }
    public bool TryGet<T>(Entity entity, out T component) where T : struct
    { Require(ScriptCapability.ReadComponents); return _world.TryGet(entity, out component); }
    public void Set<T>(Entity entity, T component) where T : struct
    { Require(ScriptCapability.WriteComponents); _world.Set(entity, component); }
    public Entity Create()
    { Require(ScriptCapability.CreateEntities); return _world.Create(); }
    public void Destroy(Entity entity)
    { Require(ScriptCapability.DestroyEntities); _world.Destroy(entity); }
    private void Require(ScriptCapability capability)
    { if ((_capabilities & capability) == 0) throw new UnauthorizedAccessException($"Script policy does not grant {capability}."); }
}

/// <summary>Game-authored behavior contract. Scripts receive only their configured engine capabilities.</summary>
public interface IVirgoScript
{
    void OnCreate(ScriptContext context);
    void OnUpdate(ScriptContext context, float deltaSeconds);
    void OnDestroy(ScriptContext context);
}

public sealed class ScriptContext
{
    public Entity Entity { get; }
    public ScriptWorldAccess World { get; }
    internal ScriptContext(Entity entity, ScriptWorldAccess world) { Entity = entity; World = world; }
}

public sealed record ScriptFault(Entity Entity, string Phase, Exception Exception, TimeSpan Elapsed);

public sealed class ScriptSystem : IVirgoSystem
{
    private readonly List<ScriptEntry> _scripts = [];
    private readonly List<ScriptFault> _faults = [];
    public IReadOnlyList<ScriptFault> Faults => _faults;
    public void Initialize(RuntimeHost runtime) => ArgumentNullException.ThrowIfNull(runtime);

    public void Attach(RuntimeHost runtime, Entity entity, IVirgoScript script, ScriptSandboxPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(runtime); ArgumentNullException.ThrowIfNull(script);
        policy = (policy ?? ScriptSandboxPolicy.Gameplay).Validate();
        if (!runtime.World.IsAlive(entity)) throw new InvalidOperationException("Script entity must be alive.");
        if (_scripts.Any(entry => entry.Entity == entity && ReferenceEquals(entry.Script, script)))
            throw new InvalidOperationException("This script is already attached to the entity.");
        var entry = new ScriptEntry(entity, script, policy, new ScriptWorldAccess(runtime.World, policy.Capabilities));
        _scripts.Add(entry);
        Invoke(entry, "create", () => script.OnCreate(Context(entry)));
    }

    public void Detach(RuntimeHost runtime, Entity entity)
    {
        for (var i = _scripts.Count - 1; i >= 0; i--)
            if (_scripts[i].Entity == entity)
            {
                var entry = _scripts[i];
                if (!entry.Disabled) Invoke(entry, "destroy", () => entry.Script.OnDestroy(Context(entry)), enforceBudget: false);
                _scripts.RemoveAt(i);
            }
    }

    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        var deltaSeconds = time.DeltaSeconds;
        for (var i = _scripts.Count - 1; i >= 0; i--)
        {
            var entry = _scripts[i];
            if (!runtime.World.IsAlive(entry.Entity)) { _scripts.RemoveAt(i); continue; }
            if (entry.Disabled) continue;
            Invoke(entry, "update", () => entry.Script.OnUpdate(Context(entry), deltaSeconds));
        }
    }

    private void Invoke(ScriptEntry entry, string phase, Action callback, bool enforceBudget = true)
    {
        var started = Stopwatch.GetTimestamp();
        try { callback(); }
        catch (Exception exception)
        {
            entry.Disabled = true;
            _faults.Add(new ScriptFault(entry.Entity, phase, exception, Stopwatch.GetElapsedTime(started)));
            return;
        }
        var elapsed = Stopwatch.GetElapsedTime(started);
        if (enforceBudget && elapsed > entry.Policy.CallbackBudget)
        {
            entry.Disabled = true;
            _faults.Add(new ScriptFault(entry.Entity, phase,
                new TimeoutException($"Script callback exceeded its {entry.Policy.CallbackBudget.TotalMilliseconds:0.###} ms budget."), elapsed));
        }
    }

    private static ScriptContext Context(ScriptEntry entry) => new(entry.Entity, entry.World);
    private sealed class ScriptEntry(Entity entity, IVirgoScript script, ScriptSandboxPolicy policy, ScriptWorldAccess world)
    {
        public Entity Entity { get; } = entity;
        public IVirgoScript Script { get; } = script;
        public ScriptSandboxPolicy Policy { get; } = policy;
        public ScriptWorldAccess World { get; } = world;
        public bool Disabled { get; set; }
    }
}
