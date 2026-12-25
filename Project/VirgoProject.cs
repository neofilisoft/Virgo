using System.Text.Json;
using System.Text.Json.Serialization;

namespace Virgo.Project;

public sealed class VirgoProject
{
    public int FormatVersion { get; set; } = 1;
    public string Name { get; set; } = "Virgo Project";
    public string StartupScene { get; set; } = "Scenes/Main.scene.json";
    public string AssetDirectory { get; set; } = "Assets";
    public string BuildDirectory { get; set; } = "Build";
    public RuntimeSettings Runtime { get; set; } = new();

    [JsonIgnore] public string RootDirectory { get; private set; } = Environment.CurrentDirectory;
    [JsonIgnore] public string ProjectFile { get; private set; } = string.Empty;
    [JsonIgnore] public string StartupScenePath => Resolve(StartupScene);
    [JsonIgnore] public string AssetDirectoryPath => Resolve(AssetDirectory);
    [JsonIgnore] public string BuildDirectoryPath => Resolve(BuildDirectory);

    public static VirgoProject Open(string projectFile)
    {
        var fullPath = Path.GetFullPath(projectFile);
        var project = JsonSerializer.Deserialize<VirgoProject>(File.ReadAllText(fullPath), Options())
            ?? throw new InvalidDataException("Project file has no project data.");
        project.ProjectFile = fullPath;
        project.RootDirectory = Path.GetDirectoryName(fullPath)!;
        project.Validate();
        return project;
    }

    public void Save(string? projectFile = null)
    {
        var fullPath = Path.GetFullPath(projectFile ?? ProjectFile);
        if (string.IsNullOrWhiteSpace(fullPath)) throw new InvalidOperationException("Project file path is required.");
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, JsonSerializer.Serialize(this, Options()));
        ProjectFile = fullPath;
        RootDirectory = Path.GetDirectoryName(fullPath)!;
    }

    public void Validate()
    {
        if (FormatVersion != 1) throw new InvalidDataException($"Unsupported Virgo project version: {FormatVersion}.");
        if (string.IsNullOrWhiteSpace(Name)) throw new InvalidDataException("Project name is required.");
        ValidateRelative(StartupScene); ValidateRelative(AssetDirectory); ValidateRelative(BuildDirectory);
    }

    private string Resolve(string relativePath) => Path.GetFullPath(Path.Combine(RootDirectory, relativePath));
    private static void ValidateRelative(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || Path.IsPathRooted(value)) throw new InvalidDataException("Project paths must be relative.");
        var normalized = value.Replace('\\', '/');
        if (normalized.Split('/').Any(segment => segment == "..")) throw new InvalidDataException("Project paths cannot leave the project directory.");
    }
    private static JsonSerializerOptions Options() => new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
}

public sealed class RuntimeSettings
{
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public bool VSync { get; set; } = true;
    public int FixedUpdateRate { get; set; } = 60;
    public string StartupScene { get; set; } = "Scenes/Main.scene.json";
}
