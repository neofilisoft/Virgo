using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Virgo.AI.Navigation;
using Virgo.Core;
using Virgo.Core.Assets;
using Virgo.Core.Audio;
using Virgo.Core.Diagnostics;
using Virgo.Core.ECS;
using Virgo.Core.Graphics;
using Virgo.Core.Input;
using Virgo.Core.Physics;
using Virgo.Core.State;
using Path = System.IO.Path;

namespace VirgoEngine;

/// <summary>Application lifecycle and environment metadata exposed at the top-level VirgoEngine API.</summary>
public static class Application
{
    private static bool _quitRequested;

    public static string Name { get; private set; } = "VirgoApp";
    public static string Version { get; private set; } = "1.1.0";
    public static string EngineVersion => "1.1.0";
    public static string DataPath { get; private set; } = AppContext.BaseDirectory;
    public static string SavePath { get; private set; } = Path.Combine(AppContext.BaseDirectory, "Data", "Save");
    public static bool IsPlaying { get; set; } = true;
    public static bool IsPaused { get; set; }
    public static bool QuitRequested => _quitRequested;

    public static void Configure(string name, string version, string? dataPath = null, string? savePath = null)
    {
        if (!string.IsNullOrWhiteSpace(name)) Name = name;
        if (!string.IsNullOrWhiteSpace(version)) Version = version;
        if (!string.IsNullOrWhiteSpace(dataPath)) DataPath = dataPath;
        if (!string.IsNullOrWhiteSpace(savePath)) SavePath = savePath;
        _quitRequested = false;
    }

    public static void Quit() => _quitRequested = true;
}

/// <summary>Frame timing utilities mirroring a Unity-style Time facade.</summary>
public static class Time
{
    public static float DeltaTime { get; private set; }
    public static double TotalTime { get; private set; }
    public static long FrameCount { get; private set; }

    public static void Update(GameTime gameTime)
    {
        ArgumentNullException.ThrowIfNull(gameTime);
        DeltaTime = (float)gameTime.ElapsedGameTime.TotalSeconds;
        TotalTime = gameTime.TotalGameTime.TotalSeconds;
        FrameCount++;
    }

    public static void Reset()
    {
        DeltaTime = 0f;
        TotalTime = 0d;
        FrameCount = 0;
    }
}

/// <summary>Logging helpers for the top-level VirgoEngine namespace.</summary>
public static class Debug
{
    public static void Log(string message) => Console.WriteLine($"[Virgo] {message}");
    public static void LogWarning(string message) => Console.WriteLine($"[Virgo WARN] {message}");
    public static void LogError(string message) => Console.Error.WriteLine($"[Virgo ERROR] {message}");
}

/// <summary>Common scalar math helpers backed by Virgo.Core.Utils.</summary>
public static class Mathf
{
    public const float Deg2Rad = MathF.PI / 180f;
    public const float Rad2Deg = 180f / MathF.PI;

    public static float Clamp(float value, float min, float max) => Math.Clamp(value, min, max);
    public static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);
    public static float Lerp(float a, float b, float t) => MathHelper.Lerp(a, b, Clamp01(t));
    public static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
    public static bool Approximately(float a, float b, float epsilon = 1e-5f) => MathF.Abs(a - b) <= epsilon;

    public static float MoveTowards(float current, float target, float maxDelta) =>
        MathUtils.MoveTowards(current, target, maxDelta);
}

/// <summary>Factory helpers for Virgo ECS worlds.</summary>
public static class ECS
{
    public static World CreateWorld() => new();
}

/// <summary>Factory helpers for 2D/3D graphics and TrueType fonts.</summary>
public static class Graphics
{
    public static SpriteRenderer2D CreateSpriteRenderer(GraphicsDevice device) => new(device);
    public static SceneRenderer3D CreateSceneRenderer(GraphicsDevice device) => new(device);

    public static TrueTypeFont LoadFont(GraphicsDevice device, string ttfPath, int pixelHeight = 20, string? familyNameOverride = null) =>
        TrueTypeFont.LoadFromFile(device, ttfPath, pixelHeight, familyNameOverride);
}

/// <summary>Factory helpers for Virgo AudioEngine.</summary>
public static class Audio
{
    public static AudioEngine CreateEngine(AudioSpeakerMode mode = AudioSpeakerMode.Stereo) =>
        new() { SpeakerMode = mode };
}

/// <summary>Factory helpers for input management.</summary>
public static class Input
{
    public static InputManager CreateManager() => new();
}

/// <summary>Factory helpers for 3D physics.</summary>
public static class Physics
{
    public static JoltPhysicsWorld CreateWorld3D() => new();
}

/// <summary>Factory helpers for asset and archive management.</summary>
public static class Resources
{
    public static ResourceManager CreateManager(
        AssetLoader loader,
        AssetRegistry registry,
        AssetStreamingService? streaming = null,
        ResourceManagerSettings? settings = null,
        string? archivePath = null) => new(loader, registry, streaming, settings, archivePath);
    public static ResourceArchive OpenArchive(string pakPath) => ResourceArchive.Open(pakPath);
    public static DLCPackageManager CreateDLCManager() => new();
}

/// <summary>Factory helpers for portable save management.</summary>
public static class Saves
{
    public static SaveStorage CreateSaveStorage(string rootDirectory, SaveStorageOptions? options = null) =>
        new(rootDirectory, options);
}

/// <summary>Diagnostics and crash reporting entrypoints.</summary>
public static class Diagnostics
{
    public static void InstallCrashReporter(CrashConfig config) => CrashReporterClient.Install(config);
}

/// <summary>Navigation and pathfinding service factory backed by DotRecast.</summary>
public static class Navigation
{
    public static INavigationService CreateService() => new NavigationService();
}
