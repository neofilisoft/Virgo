namespace Virgo.Framework.RHI;

/// <summary>Vulkan backend. Adapter enumeration uses the real Vulkan loader; no rendering device is created yet.</summary>
public sealed class VulkanRHI : IRenderBackend
{
    private IReadOnlyList<RenderAdapterInfo>? _cached;
    private string? _reason;

    public RenderApi Api => RenderApi.Vulkan;

    public bool IsSupportedOnCurrentPlatform =>
        OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    public IReadOnlyList<RenderAdapterInfo> ProbeAdapters()
    {
        if (_cached is not null) return _cached;

        if (!VulkanNative.TryEnumerate(out var adapters, out var error))
        {
            _reason = error;
            _cached = [];
            return _cached;
        }

        _reason = string.Empty;
        _cached = adapters;
        return _cached;
    }

    public string GetUnavailableReason()
    {
        if (!IsSupportedOnCurrentPlatform) return "The Vulkan loader is only wired for Windows, Linux and macOS targets.";
        if (_cached is null) ProbeAdapters();
        if (!string.IsNullOrEmpty(_reason)) return _reason!;
        return "Adapter enumeration succeeded, but Virgo has no Vulkan swapchain or command submission yet, so a rendering device cannot be created.";
    }
}
