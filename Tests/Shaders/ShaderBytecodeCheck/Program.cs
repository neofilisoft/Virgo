using Microsoft.Xna.Framework;
using Virgo.Core.Graphics;

string artifactRoot = args.FirstOrDefault(a => !a.StartsWith('-')) ?? ResolveRoot();
var library = new ShaderBytecodeLibrary(artifactRoot);

var artifacts = library.DiscoverArtifacts();
Console.WriteLine($"Shaders root: {library.RootDirectory}");
Console.WriteLine($"Artifacts: {artifacts.Count}");
foreach (var artifact in artifacts) Console.WriteLine($"  {artifact}");

int failures = 0;
foreach (var name in new[] { "Standard3D", "ShadowDepth", "PostProcess", "Sprite2D", "Sky", "Particle", "MToon", "MToonOutline", "PBR" })
{
    foreach (var stage in new[] { "vs", "ps" })
    {
        if (!library.TryLoad(name, stage, out var bytecode))
        {
            Console.WriteLine($"FAIL load {name}.{stage}");
            failures++;
            continue;
        }

        if (bytecode.Format == ShaderBytecodeFormat.Unknown || bytecode.IsEmpty)
        {
            Console.WriteLine($"FAIL format {name}.{stage}");
            failures++;
            continue;
        }

        Console.WriteLine($"OK   {name}.{stage} {bytecode.Format} {bytecode.Data.Length} bytes");
    }
}

if (library.TryLoad("Standard3D", "vs", out var again) && !ReferenceEquals(again, library.Load("Standard3D", "vs")))
{
    Console.WriteLine("FAIL cache did not return the same instance");
    failures++;
}

if (ShaderBytecodeLibrary.DetectFormat([1, 2, 3, 4, 5, 6, 7, 8]) != ShaderBytecodeFormat.Unknown)
{
    Console.WriteLine("FAIL garbage detected as a shader container");
    failures++;
}

library.Dispose();
Console.WriteLine(failures == 0 ? "SHADER BYTECODE OK" : $"SHADER BYTECODE FAILURES {failures}");
return failures == 0 ? 0 : 1;

static string ResolveRoot()
{
    var probe = AppContext.BaseDirectory;
    for (int i = 0; i < 8 && !string.IsNullOrEmpty(probe); i++)
    {
        var candidate = System.IO.Path.Combine(probe, "Engine", "Shaders", "Compiled");
        if (Directory.Exists(candidate)) return candidate;
        probe = System.IO.Path.GetDirectoryName(probe) ?? string.Empty;
    }
    return System.IO.Path.Combine(Environment.CurrentDirectory, "Engine", "Shaders", "Compiled");
}
