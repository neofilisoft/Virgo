using Microsoft.Xna.Framework;
using Virgo.AI.Navigation;
using Virgo.Core.Assets;
using Virgo.Core.ECS;
using Virgo.Runtime.Performance;
using System.Diagnostics;

namespace Virgo.Runtime;

public interface IVirgoSystem
{
    void Initialize(RuntimeHost runtime);
    void Update(RuntimeHost runtime, in FrameTime time);
}

public readonly record struct FrameTime(float DeltaSeconds, double TotalSeconds, long Frame);

/// <summary>Fixed-rate simulation with bounded catch-up, used by both editor play mode and game runtime.</summary>
public sealed class RuntimeHost : IDisposable
{
    private readonly List<IVirgoSystem> _systems = [];
    private readonly List<IVirgoSystem> _pendingSystems = [];
    private double _accumulator;
    private double _total;
    private long _frame;
    private bool _isUpdating;
    private bool _disposed;
    private VirgoScene? _pendingScene;
    private float _fixedDeltaSeconds = 1f / 60f;
    private int _maximumCatchUpSteps = 5;

    public World World { get; } = new();
    public VirgoScene Scene { get; private set; } = new();
    public long SceneRevision { get; private set; }
    public event Action<VirgoScene>? SceneLoaded;
    public PerformanceMonitor Performance { get; } = new();
    public INavigationService Navigation { get; } = new NavigationService();
    public DLCPackageManager Packages { get; } = new();
    public ScriptCommandBuffer ScriptCommands { get; } = new();
    public float FixedDeltaSeconds
    {
        get => _fixedDeltaSeconds;
        set
        {
            if (!float.IsFinite(value) || value <= 0)
                throw new ArgumentOutOfRangeException(nameof(value), "The fixed step must be a finite value greater than zero.");
            _fixedDeltaSeconds = value;
        }
    }

    public int MaximumCatchUpSteps
    {
        get => _maximumCatchUpSteps;
        set
        {
            if (value <= 0)
                throw new ArgumentOutOfRangeException(nameof(value), "At least one fixed update must be allowed per frame.");
            _maximumCatchUpSteps = value;
        }
    }

    public void AddSystem(IVirgoSystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        if (_systems.Contains(system) || _pendingSystems.Contains(system))
            throw new InvalidOperationException("The system is already registered with this runtime.");

        if (_isUpdating)
        {
            _pendingSystems.Add(system);
            return;
        }

        RegisterSystem(system);
    }

    private void RegisterSystem(IVirgoSystem system)
    {
        system.Initialize(this);
        _systems.Add(system);
    }

    private void RegisterPendingSystems()
    {
        if (_pendingSystems.Count == 0) return;
        var pending = _pendingSystems.ToArray();
        _pendingSystems.Clear();
        foreach (var system in pending) RegisterSystem(system);
    }

    public void LoadScene(string file)
    {
        var nextScene = VirgoScene.Load(file);
        LoadScene(nextScene);
    }

    public void LoadScene(VirgoScene nextScene)
    {
        ArgumentNullException.ThrowIfNull(nextScene);
        nextScene.Validate();
        if (_isUpdating)
        {
            _pendingScene = nextScene;
            return;
        }
        ApplyScene(nextScene);
    }

    private void ApplyScene(VirgoScene nextScene)
    {
        nextScene.Instantiate(World);
        Scene = nextScene;
        SceneRevision++;
        _accumulator = 0;
        SceneLoaded?.Invoke(nextScene);
    }

    public void Update(GameTime gameTime)
    {
        ArgumentNullException.ThrowIfNull(gameTime);
        if (_isUpdating)
            throw new InvalidOperationException("RuntimeHost.Update cannot be called recursively.");

        var elapsedSeconds = gameTime.ElapsedGameTime.TotalSeconds;
        Performance.BeginFrame(elapsedSeconds);
        var timer = Stopwatch.StartNew();
        var steps = 0;
        var completed = false;
        _isUpdating = true;
        try
        {
            var fixedDeltaSeconds = FixedDeltaSeconds;
            var maximumCatchUpSteps = MaximumCatchUpSteps;
            _accumulator += Math.Min(elapsedSeconds, fixedDeltaSeconds * maximumCatchUpSteps);
            while (_accumulator >= fixedDeltaSeconds && steps < maximumCatchUpSteps)
            {
                steps++;
                _total += fixedDeltaSeconds;
                _frame++;
                var frame = new FrameTime(fixedDeltaSeconds, _total, _frame);
                foreach (var system in _systems) system.Update(this, in frame);
                _accumulator -= fixedDeltaSeconds;
            }

            if (_accumulator >= fixedDeltaSeconds && steps == maximumCatchUpSteps) _accumulator = 0;
            completed = true;
        }
        finally
        {
            _isUpdating = false;
            try
            {
                var pendingScene = _pendingScene;
                _pendingScene = null;
                if (completed && pendingScene is not null) ApplyScene(pendingScene);
                RegisterPendingSystems();
                ScriptCommands.Flush(World);
            }
            finally
            {
                timer.Stop();
                Performance.RecordUpdate(timer.Elapsed, steps);
            }
        }
    }

    public void RecordDraw(Action draw)
    {
        var elapsed = PerformanceMonitor.Measure(draw);
        Performance.RecordDraw(elapsed);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Packages.Dispose();
    }
}
