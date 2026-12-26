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

public sealed record RenderBackendCapabilities(
    bool SupportsMultisampling,
    bool SupportsRenderTargets,
    bool SupportsInstancing,
    int ActiveSampleCount);

/// <summary>Platform-facing graphics operations exposed by the currently selected backend.</summary>
public interface IRenderHardwareInterface
{
    RenderApi Api { get; }
    RenderBackendCapabilities Capabilities { get; }
    GraphicsDevice Device { get; }
    void BeginFrame(Color clearColor);
    void BindRenderTarget(RenderTarget2D? target);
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
