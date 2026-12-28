using Microsoft.Xna.Framework.Graphics;

namespace Virgo.Framework.RHI;

/// <summary>Per-backend result of an adapter probe, including the reason when a backend cannot be used.</summary>
public sealed record RenderBackendProbe(RenderApi Api, bool Supported, int AdapterCount, string Reason, IReadOnlyList<RenderAdapterInfo> Adapters)
{
    public bool HasAdapters => AdapterCount > 0;
}

/// <summary>Discovers backends, probes their adapters and selects the one to use at startup.</summary>
public sealed class RHISelector
{
    private readonly List<IRenderBackend> _backends = [];

    public RHISelector() { }

    public RHISelector(IEnumerable<IRenderBackend> backends)
    {
        ArgumentNullException.ThrowIfNull(backends);
        foreach (var backend in backends)
        {
            ArgumentNullException.ThrowIfNull(backend);
            Add(backend);
        }
    }

    public IReadOnlyList<IRenderBackend> Backends => _backends;

    /// <summary>Backend preference used when the caller does not specify one.</summary>
    public static IReadOnlyList<RenderApi> DefaultOrder { get; } =
        OperatingSystem.IsMacOS()
            ? [RenderApi.Metal, RenderApi.Vulkan, RenderApi.OpenGL]
            : [RenderApi.Direct3D12, RenderApi.Vulkan, RenderApi.OpenGL];

    /// <summary>Registers the standard backends. Pass the live MonoGame device so OpenGL can report real capabilities.</summary>
    public static RHISelector CreateDefault(GraphicsDevice? device = null) =>
        new([new VulkanRHI(), new Direct3D12RHI(), new MetalRHI(), new OpenGlRHI(device)]);

    public void Add(IRenderBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        if (_backends.Any(existing => existing.Api == backend.Api))
            throw new InvalidOperationException($"Backend {backend.Api} is already registered.");
        _backends.Add(backend);
    }

    public IRenderBackend? Get(RenderApi api) => _backends.FirstOrDefault(backend => backend.Api == api);

    /// <summary>Probes every registered backend. Never throws: failures are reported through the reason string.</summary>
    public IReadOnlyList<RenderBackendProbe> ProbeAll()
    {
        var probes = new List<RenderBackendProbe>(_backends.Count);
        foreach (var backend in _backends)
        {
            if (!backend.IsSupportedOnCurrentPlatform)
            {
                probes.Add(new RenderBackendProbe(backend.Api, false, 0, backend.GetUnavailableReason(), []));
                continue;
            }

            IReadOnlyList<RenderAdapterInfo> adapters;
            try
            {
                adapters = backend.ProbeAdapters();
            }
            catch (Exception exception)
            {
                probes.Add(new RenderBackendProbe(backend.Api, true, 0, $"{exception.GetType().Name}: {exception.Message}", []));
                continue;
            }

            string reason = adapters.Count > 0 ? string.Empty : backend.GetUnavailableReason();
            probes.Add(new RenderBackendProbe(backend.Api, true, adapters.Count, reason, adapters));
        }

        return probes;
    }

    /// <summary>Returns the first usable backend that reports at least one adapter, honouring <paramref name="preference"/>.</summary>
    public RenderBackendProbe? Select(RenderApi? preference = null)
    {
        var probes = ProbeAll();

        if (preference is RenderApi preferred)
        {
            var match = probes.FirstOrDefault(probe => probe.Api == preferred && probe.HasAdapters);
            if (match is not null) return match;
        }

        foreach (var api in DefaultOrder)
        {
            var match = probes.FirstOrDefault(probe => probe.Api == api && probe.HasAdapters);
            if (match is not null) return match;
        }

        return null;
    }
}
