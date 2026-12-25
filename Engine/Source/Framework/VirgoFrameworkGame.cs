using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Virgo.Framework;

public enum AntiAliasingMode { None, Msaa, Fxaa, Taa, Fsr }

public sealed record AntiAliasingSettings(AntiAliasingMode Mode = AntiAliasingMode.None, int Samples = 0)
{
    public AntiAliasingSettings Validate()
    {
        if (Mode == AntiAliasingMode.Msaa && Samples is not (4 or 8))
            throw new ArgumentOutOfRangeException(nameof(Samples), "MSAA supports x4 or x8 sample requests.");
        if (Mode != AntiAliasingMode.Msaa && Samples != 0)
            throw new ArgumentException("Sample count applies only to MSAA.", nameof(Samples));
        return this;
    }
}

public sealed record DisplaySettings(
    int Width = 1920,
    int Height = 1080,
    bool VSync = true,
    bool Fullscreen = false,
    bool MultiSampling = false,
    bool AllowUserResizing = false,
    AntiAliasingSettings? AntiAliasing = null)
{
    public DisplaySettings Validate()
    {
        if (Width is < 320 or > 16384) throw new ArgumentOutOfRangeException(nameof(Width), "Display width must be between 320 and 16384 pixels.");
        if (Height is < 200 or > 16384) throw new ArgumentOutOfRangeException(nameof(Height), "Display height must be between 200 and 16384 pixels.");
        (AntiAliasing ?? new AntiAliasingSettings(MultiSampling ? AntiAliasingMode.Msaa : AntiAliasingMode.None, MultiSampling ? 4 : 0)).Validate();
        return this;
    }

    public static DisplaySettings FullHd { get; } = new(1920, 1080, VSync: true, MultiSampling: true);
}

/// <summary>Reusable platform/window base for games built on Virgo.</summary>
public abstract class VirgoFrameworkGame : Game
{
    private delegate int SdlSetRelativeMouseModeDelegate(int enabled);

    private static DynamicLibrary? _sdlLib;
    private static SdlSetRelativeMouseModeDelegate? _sdlSetRelativeMouseMode;
    private static bool _sdlChecked;

    protected GraphicsDeviceManager Graphics { get; }
    public DisplaySettings CurrentDisplaySettings { get; private set; }
    public bool IsInputSuspended { get; private set; }
    public bool RelativeMouseMode { get; private set; }

    protected VirgoFrameworkGame(DisplaySettings? settings = null)
    {
        var display = (settings ?? new DisplaySettings()).Validate();
        CurrentDisplaySettings = display;
        Graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = display.Width,
            PreferredBackBufferHeight = display.Height,
            SynchronizeWithVerticalRetrace = display.VSync,
            IsFullScreen = display.Fullscreen,
            PreferMultiSampling = display.MultiSampling
        };
        Graphics.PreparingDeviceSettings += (_, args) =>
        {
            var aa = display.AntiAliasing ?? new AntiAliasingSettings(display.MultiSampling ? AntiAliasingMode.Msaa : AntiAliasingMode.None, display.MultiSampling ? 4 : 0);
            if (aa.Mode is AntiAliasingMode.Taa or AntiAliasingMode.Fsr)
                throw new NotSupportedException($"{aa.Mode} is configured but has no shader pipeline in the current DesktopGL backend.");
            args.GraphicsDeviceInformation.PresentationParameters.MultiSampleCount = aa.Mode == AntiAliasingMode.Msaa ? aa.Samples : 0;
        };
        Window.AllowUserResizing = display.AllowUserResizing;
        IsFixedTimeStep = false;
    }

    public void ApplyDisplaySettings(DisplaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        var aa = settings.AntiAliasing ?? new AntiAliasingSettings(settings.MultiSampling ? AntiAliasingMode.Msaa : AntiAliasingMode.None, settings.MultiSampling ? 4 : 0);
        if (aa.Mode is AntiAliasingMode.Taa or AntiAliasingMode.Fsr)
            throw new NotSupportedException($"{aa.Mode} is configured but has no shader pipeline in the current DesktopGL backend.");
        Graphics.PreferredBackBufferWidth = settings.Width;
        Graphics.PreferredBackBufferHeight = settings.Height;
        Graphics.SynchronizeWithVerticalRetrace = settings.VSync;
        Graphics.IsFullScreen = settings.Fullscreen;
        Graphics.PreferMultiSampling = settings.MultiSampling;
        Graphics.PreparingDeviceSettings += (_, args) => args.GraphicsDeviceInformation.PresentationParameters.MultiSampleCount = aa.Mode == AntiAliasingMode.Msaa ? aa.Samples : 0;
        Window.AllowUserResizing = settings.AllowUserResizing;
        Graphics.ApplyChanges();
        CurrentDisplaySettings = settings;
    }

    public bool IsMouseInsideWindow(MouseState mouse)
    {
        var bounds = Window.ClientBounds;
        return mouse.X >= 0 && mouse.X < bounds.Width &&
               mouse.Y >= 0 && mouse.Y < bounds.Height;
    }

    public void LockMouseToCenter()
    {
        if (!IsActive) return;
        var bounds = Window.ClientBounds;
        if (bounds.Width > 0 && bounds.Height > 0)
            Mouse.SetPosition(bounds.Width / 2, bounds.Height / 2);
    }

    public bool SetRelativeMouseMode(bool enabled)
    {
        if (!EnsureSdlRelativeMouse())
            return false;
        int rc = _sdlSetRelativeMouseMode!(enabled ? 1 : 0);
        if (rc == 0)
            RelativeMouseMode = enabled;
        return rc == 0;
    }

    protected override void OnDeactivated(object sender, EventArgs args)
    {
        base.OnDeactivated(sender, args);
        IsInputSuspended = true;
        IsMouseVisible = true;
        if (RelativeMouseMode)
            SetRelativeMouseMode(false);
    }

    protected override void OnActivated(object sender, EventArgs args)
    {
        base.OnActivated(sender, args);
        IsInputSuspended = false;
    }

    private static bool EnsureSdlRelativeMouse()
    {
        if (_sdlChecked) return _sdlSetRelativeMouseMode is not null;
        _sdlChecked = true;
        string[] sdlNames = OperatingSystem.IsWindows() ? ["SDL2.dll"] :
            OperatingSystem.IsMacOS() ? ["libSDL2.dylib", "libSDL2-2.0.0.dylib"] :
            ["libSDL2-2.0.so.0", "libSDL2.so"];
        foreach (var name in sdlNames)
        {
            if (DynamicLibrary.TryLoad(name, out var lib) && lib is not null)
            {
                if (lib.TryGetFunction<SdlSetRelativeMouseModeDelegate>("SDL_SetRelativeMouseMode", out var fn) && fn is not null)
                {
                    _sdlLib = lib;
                    _sdlSetRelativeMouseMode = fn;
                    return true;
                }
                lib.Dispose();
            }
        }
        return false;
    }
}
