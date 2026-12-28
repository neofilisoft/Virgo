using System.Text.Json;

namespace Virgo.Project;

public sealed class ProjectManifest
{
    public int FormatVersion { get; set; } = 1;
    public string Name { get; set; } = "Virgo Game";
    public string Codename { get; set; } = "App";
    public string ExecutableName { get; set; } = "VirgoGame";
    public string Version { get; set; } = "1.0.0";
    public string EngineVersion { get; set; } = "1.1.0";
    public string BuildProject { get; set; } = "manifest.csproj";
    public string AssetsDirectory { get; set; } = "assets";
    public string Font { get; set; } = "NotoSansJP-VF.ttf";
    public string SaveExtension { get; set; } = ".sav";
    public bool EnablePhysics3D { get; set; }
    public bool EnableLuaScripting { get; set; }
    public bool EncryptResources { get; set; } = true;

    public static ProjectManifest Load(string manifestPath)
    {
        var full = Path.GetFullPath(manifestPath);
        if (!File.Exists(full))
            throw new FileNotFoundException("Project manifest was not found.", full);

        return JsonSerializer.Deserialize<ProjectManifest>(File.ReadAllText(full), new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidDataException($"Invalid project manifest: {full}");
    }
}
