using Virgo.Framework;
using Virgo.Framework.RHI;

var selector = RHISelector.CreateDefault();
var probes = selector.ProbeAll();

Console.WriteLine($"Backends registered: {probes.Count}");
int usable = 0;
foreach (var probe in probes)
{
    Console.WriteLine($"[{probe.Api}] supported={probe.Supported} adapters={probe.AdapterCount}");
    foreach (var adapter in probe.Adapters)
        Console.WriteLine($"    {adapter.Name}  memory={adapter.DedicatedVideoMemory}");
    if (!string.IsNullOrEmpty(probe.Reason))
        Console.WriteLine($"    reason: {probe.Reason}");
    if (probe.HasAdapters) usable++;
}

foreach (var api in new[] { RenderApi.OpenGL, RenderApi.Vulkan, RenderApi.Direct3D12, RenderApi.Metal })
{
    if (!probes.Any(probe => probe.Api == api))
    {
        Console.WriteLine($"FAIL backend {api} was not probed");
        return 1;
    }
}

foreach (var probe in probes.Where(p => !p.Supported || !p.HasAdapters))
{
    if (string.IsNullOrWhiteSpace(probe.Reason))
    {
        Console.WriteLine($"FAIL backend {probe.Api} gave no reason for being unusable");
        return 1;
    }
}

var selected = selector.Select();
if (selected is null)
{
    Console.WriteLine("FAIL no backend reported a usable adapter");
    return 1;
}

Console.WriteLine($"Selected: {selected.Api} -> {selected.Adapters[0].Name}");
Console.WriteLine(usable > 0 ? "RHI BACKEND PROBE OK" : "RHI BACKEND PROBE EMPTY");
return usable > 0 ? 0 : 1;
