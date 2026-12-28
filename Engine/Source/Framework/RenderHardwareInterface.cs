using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Virgo.Framework;

public enum RenderApi
{
    OpenGL,
    Vulkan,
    Direct3D12,
    Metal
}

/// <summary>Graphics feature set reported by a backend for the active adapter.</summary>
public sealed record RenderBackendCapabilities(
    bool SupportsMultisampling,
    bool SupportsRenderTargets,
    bool SupportsInstancing,
    int ActiveSampleCount,
    bool SupportsCompute = false,
    int MaxTextureSize = 0,
    string DeviceName = "",
    string DriverInfo = "");

/// <summary>One GPU adapter exposed by a backend.</summary>
public sealed record RenderAdapterInfo(string Name, long DedicatedVideoMemory, object? NativeHandle = null);

/// <summary>Platform-facing graphics operations exposed by the currently selected backend.</summary>
public interface IRenderHardwareInterface
{
    RenderApi Api { get; }
    RenderBackendCapabilities Capabilities { get; }
    GraphicsDevice Device { get; }
    void BeginFrame(Color clearColor);
    void BindRenderTarget(RenderTarget2D? target);
}

/// <summary>A backend that can be probed for adapters before any device is created.</summary>
public interface IRenderBackend
{
    RenderApi Api { get; }

    /// <summary>False when the platform binary for this backend is missing (for example Metal on Windows).</summary>
    bool IsSupportedOnCurrentPlatform { get; }

    IReadOnlyList<RenderAdapterInfo> ProbeAdapters();

    /// <summary>Explains why <see cref="ProbeAdapters"/> returned nothing, or an empty string when it succeeded.</summary>
    string GetUnavailableReason();
}

/// <summary>Backend that owns a live graphics device.</summary>
public interface IRenderDevice : IRenderHardwareInterface, IDisposable
{
    RenderAdapterInfo Adapter { get; }
}


/// <summary>RHI adapter for the installed MonoGame DesktopGL backend.</summary>
public sealed class MonoGameDesktopGLRhi : IRenderHardwareInterface
{
    public RenderApi Api => RenderApi.OpenGL;
    public GraphicsDevice Device { get; }
    public RenderBackendCapabilities Capabilities { get; }

    public MonoGameDesktopGLRhi(GraphicsDevice device)
    {
        Device = device ?? throw new ArgumentNullException(nameof(device));
        var sampleCount = device.PresentationParameters.MultiSampleCount;
        Capabilities = new RenderBackendCapabilities(
            SupportsMultisampling: true,
            SupportsRenderTargets: true,
            SupportsInstancing: true,
            ActiveSampleCount: sampleCount);
    }

    public void BeginFrame(Color clearColor) => Device.Clear(clearColor);
    public void BindRenderTarget(RenderTarget2D? target) => Device.SetRenderTarget(target);
}
