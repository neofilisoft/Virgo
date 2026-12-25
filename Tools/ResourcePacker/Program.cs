using System.Text.Json;
using Virgo.Core.Assets;

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: ResourcePacker <sourceDir> <outputPak> [passphrase]");
    return 1;
}

string sourceDir = Path.GetFullPath(args[0]);
string outputPak = Path.GetFullPath(args[1]);
string? passphrase = args.Length >= 3 ? args[2] : null;

var entries = ResourceArchive.PackDirectory(sourceDir, outputPak, passphrase);
string manifestPath = Path.ChangeExtension(outputPak, ".sha256.json");
File.WriteAllText(manifestPath, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Packed {entries.Count} resources into {outputPak} with SHA-256 manifest.");
return 0;
