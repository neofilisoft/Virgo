using System.Runtime.InteropServices;

namespace Virgo.Framework.RHI;

/// <summary>Metal backend. Virgo has no Metal bridge yet, so the backend reports why it cannot be used.</summary>
public sealed class MetalRHI : IRenderBackend
{
    public RenderApi Api => RenderApi.Metal;

    public bool IsSupportedOnCurrentPlatform => OperatingSystem.IsMacOS();

    /// <summary>True when the platform Metal framework is present (macOS ships it with the OS).</summary>
    public bool IsNativeFrameworkAvailable
    {
        get
        {
            if (!OperatingSystem.IsMacOS()) return false;
            return NativeLibrary.TryLoad("/System/Library/Frameworks/Metal.framework/Metal", out IntPtr handle) && handle != IntPtr.Zero;
        }
    }

    public IReadOnlyList<RenderAdapterInfo> ProbeAdapters() => [];

    public string GetUnavailableReason()
    {
        if (!OperatingSystem.IsMacOS()) return "Metal is only available on macOS; on this platform use OpenGL, Vulkan or Direct3D 12.";
        if (!IsNativeFrameworkAvailable) return "The system Metal framework could not be loaded.";
        return "Metal is present but Virgo has no Objective-C bridge, so no Metal device can be created.";
    }
}
