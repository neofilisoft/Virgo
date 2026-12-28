using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Virgo.Framework.RHI;

/// <summary>OpenGL backend. Adapter probing works without a device; a device is adopted from the running MonoGame GraphicsDevice.</summary>
public sealed class OpenGlRHI : IRenderBackend
{
    private readonly GraphicsDevice? _device;

    public OpenGlRHI(GraphicsDevice? device = null) => _device = device;

    public RenderApi Api => RenderApi.OpenGL;

    public bool IsSupportedOnCurrentPlatform => OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    /// <summary>Wraps an active device so the backend can report real capabilities.</summary>
    public IRenderDevice Adopt(GraphicsDevice device) => new OpenGlDevice(device);

    public IReadOnlyList<RenderAdapterInfo> ProbeAdapters()
    {
        if (_device is null) return [];
        string description = _device.Adapter.Description;
        return [new RenderAdapterInfo(string.IsNullOrWhiteSpace(description) ? "OpenGL device" : description, 0, _device.Adapter)];
    }

    public string GetUnavailableReason()
    {
        if (!IsSupportedOnCurrentPlatform) return "OpenGL is only wired for Windows, Linux and macOS desktop targets.";
        return _device is null ? "Requires an active MonoGame GraphicsDevice (DesktopGL) before adapters can be probed." : string.Empty;
    }

    private sealed class OpenGlDevice : IRenderDevice
    {
        private readonly GraphicsDevice _device;

        public OpenGlDevice(GraphicsDevice device)
        {
            ArgumentNullException.ThrowIfNull(device);
            _device = device;
            string description = string.IsNullOrWhiteSpace(device.Adapter.Description) ? "OpenGL device" : device.Adapter.Description;
            Capabilities = new RenderBackendCapabilities(
                SupportsMultisampling: true,
                SupportsRenderTargets: true,
                SupportsInstancing: true,
                ActiveSampleCount: device.PresentationParameters.MultiSampleCount,
                SupportsCompute: false,
                MaxTextureSize: 0,
                DeviceName: description,
                DriverInfo: $"DesktopGL / GLSL {device.GraphicsProfile}");
            Adapter = new RenderAdapterInfo(description, 0, device.Adapter);
        }

        public RenderApi Api => RenderApi.OpenGL;
        public RenderBackendCapabilities Capabilities { get; }
        public GraphicsDevice Device => _device;
        public RenderAdapterInfo Adapter { get; }

        public void BeginFrame(Color clearColor) => _device.Clear(clearColor);
        public void BindRenderTarget(RenderTarget2D? target) => _device.SetRenderTarget(target);
        public void Dispose() { }
    }
}
