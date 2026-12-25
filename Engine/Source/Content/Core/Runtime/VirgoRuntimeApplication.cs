using Microsoft.Xna.Framework;
using Virgo.Core.Assets;
using Virgo.Core.Config;
using Virgo.Core.Diagnostics;
using Virgo.Core.Graphics;
using Virgo.Framework;

namespace Virgo.Runtime;

/// <summary>Base application for games that use Virgo's runtime systems and framework boundary.</summary>
public abstract class VirgoRuntimeApplication : VirgoFrameworkGame
{
    private bool _runtimeConfigured;

    public RuntimeHost Runtime { get; } = new();
    public EngineConfigIni EngineConfig { get; }
    private AssetStreamingService? _assetStreaming;

    /// <summary>Resolves the current ECS into render input for the frame.</summary>
    protected RenderScene3D BuildRenderScene(Color clearColor, IReadOnlyList<DirectionalLight>? lights = null,
        Func<int, ImportedModel?>? resolveMesh = null, IEnumerable<Particle3D>? particles = null) =>
        ECSRenderSceneBuilder.Build(Runtime.World, clearColor, lights, resolveMesh, particles);

    /// <summary>Registers a streaming service whose GPU uploads are pumped on the game thread each frame.</summary>
    protected void UseAssetStreaming(AssetStreamingService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        if (_assetStreaming is not null) throw new InvalidOperationException("An asset streaming service is already registered.");
        _assetStreaming = service;
    }

    protected VirgoRuntimeApplication(DisplaySettings? displaySettings = null, string? configFilePath = null)
        : this(displaySettings, EngineConfigIni.LoadOrCreate(configFilePath ?? Path.Combine(Environment.CurrentDirectory, "config.ini")))
    {
    }

    private VirgoRuntimeApplication(DisplaySettings? displaySettings, EngineConfigIni engineConfig)
        : base(displaySettings ?? engineConfig.ToDisplaySettings())
    {
        EngineConfig = engineConfig;
    }

    /// <summary>Called once before runtime updates begin so the game can register its systems.</summary>
    protected virtual void ConfigureRuntime(RuntimeHost runtime)
    {
    }

    /// <summary>Called after the platform and graphics device have initialized.</summary>
    protected virtual void OnRuntimeReady()
    {
    }

    /// <summary>Called once per rendered frame after fixed simulation updates.</summary>
    protected virtual void UpdateFrame(GameTime gameTime)
    {
    }

    /// <summary>Called once per rendered frame. Override to issue game rendering commands.</summary>
    protected virtual void DrawFrame(GameTime gameTime)
    {
    }

    protected sealed override void Initialize()
    {
        if (_runtimeConfigured)
            throw new InvalidOperationException("Virgo runtime has already been configured.");

        CrashReporterClient.Install(new CrashConfig(AppName: Window.Title));
        ConfigureRuntime(Runtime);
        _runtimeConfigured = true;
        base.Initialize();
        OnRuntimeReady();
    }

    protected sealed override void Update(GameTime gameTime)
    {
        _assetStreaming?.PumpGpuUploads();
        Runtime.Update(gameTime);
        UpdateFrame(gameTime);
        base.Update(gameTime);
    }

    protected sealed override void Draw(GameTime gameTime)
    {
        Runtime.RecordDraw(() => DrawFrame(gameTime));
        base.Draw(gameTime);
    }
}
