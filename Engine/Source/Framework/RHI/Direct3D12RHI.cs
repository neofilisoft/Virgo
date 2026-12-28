namespace Virgo.Framework.RHI;

/// <summary>Direct3D 12 backend. Adapter enumeration uses DXGI; no D3D12 device is created yet.</summary>
public sealed class Direct3D12RHI : IRenderBackend
{
    private IReadOnlyList<RenderAdapterInfo>? _cached;
    private string? _reason;

    public RenderApi Api => RenderApi.Direct3D12;

    public bool IsSupportedOnCurrentPlatform => OperatingSystem.IsWindows();

    public IReadOnlyList<RenderAdapterInfo> ProbeAdapters()
    {
        if (_cached is not null) return _cached;

        if (!Direct3D12Native.TryEnumerate(out var adapters, out var error))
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
        if (!IsSupportedOnCurrentPlatform) return "Direct3D 12 is only available on Windows.";
        if (_cached is null) ProbeAdapters();
        if (!string.IsNullOrEmpty(_reason)) return _reason!;
        return "Adapter enumeration succeeded, but Virgo has no D3D12 command queues or swapchain yet, so a rendering device cannot be created.";
    }
}
