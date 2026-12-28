using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;

namespace Virgo.Tools.ProjectHome;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    [STAThread]
    private static int Main(string[] args)
    {
        string virgoRoot = ResolveVirgoRoot();

        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
            return RunSelfTest(virgoRoot);

        ApplicationConfiguration.Initialize();
        Application.Run(new ProjectHomeForm(virgoRoot));
        return 0;
    }

    private static int RunSelfTest(string virgoRoot)
    {
        var installs = ProjectHomeService.DiscoverInstalls(virgoRoot);
        if (installs.Count == 0)
        {
            Console.Error.WriteLine("ProjectHome self-test failed: no Virgo Editor installs discovered.");
            return 1;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), $"virgo-projecthome-{Guid.NewGuid():N}");
        try
        {
            var created = ProjectHomeService.CreateProject(tempDir, "SampleGame", "Sample", virgoRoot, installs[0].Version);
            var scanned = ProjectHomeService.ScanProjects(tempDir);
            if (scanned.Count != 1 || scanned[0].Name != "SampleGame" || scanned[0].EngineVersion != installs[0].Version)
            {
                Console.Error.WriteLine("ProjectHome self-test failed: project scaffold/scan mismatch.");
                return 1;
            }
            if (!File.Exists(Path.Combine(created, "manifest.json")) || !File.Exists(Path.Combine(created, "Game.cs")))
            {
                Console.Error.WriteLine("ProjectHome self-test failed: missing generated files.");
                return 1;
            }
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }

        Console.WriteLine($"ProjectHome self-test passed: {installs.Count} editor install(s), scaffold & manifest scan verified.");
        return 0;
    }

    internal static string ResolveVirgoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Virgo.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        var cwd = new DirectoryInfo(Environment.CurrentDirectory);
        for (int i = 0; i < 6 && cwd is not null; i++)
        {
            if (File.Exists(Path.Combine(cwd.FullName, "Virgo.csproj")))
                return cwd.FullName;
            cwd = cwd.Parent;
        }
        return Environment.CurrentDirectory;
    }

    internal sealed record EditorInstall(string Version, string Channel, string RootPath, IReadOnlyList<EditorModule> Modules);
    internal sealed record EditorModule(string Id, string Name, string Category, bool Installed);

    internal sealed class ManifestDto
    {
        public int FormatVersion { get; set; } = 1;
        public string Name { get; set; } = "Virgo Game";
        public string Codename { get; set; } = "App";
        public string ExecutableName { get; set; } = "VirgoGame";
        public string Version { get; set; } = "1.0.0";
        public string EngineVersion { get; set; } = "1.1.0";
        public string BuildProject { get; set; } = "manifest.csproj";
        public bool EnablePhysics3D { get; set; }
        public bool EnableLuaScripting { get; set; }
        public bool EncryptResources { get; set; } = true;
    }

    internal sealed record DiscoveredProject(
        string Name,
        string Codename,
        string Version,
        string EngineVersion,
        string DirectoryPath,
        string ManifestPath,
        string BuildProjectPath,
        string ExecutablePath,
        bool EnablePhysics3D,
        bool EnableLuaScripting);

    internal static class ProjectHomeService
    {
        public static IReadOnlyList<EditorInstall> DiscoverInstalls(string virgoRoot)
        {
            var list = new List<EditorInstall>();
            string hubDir = Path.Combine(virgoRoot, "Hub", "Editor");
            if (Directory.Exists(hubDir))
            {
                foreach (var verDir in Directory.EnumerateDirectories(hubDir).OrderByDescending(Path.GetFileName))
                {
                    string metaPath = Path.Combine(verDir, "metadata.hub.json");
                    string modulesPath = Path.Combine(verDir, "modules.json");
                    if (!File.Exists(metaPath)) continue;

                    using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
                    string ver = doc.RootElement.TryGetProperty("version", out var vEl) ? vEl.GetString() ?? Path.GetFileName(verDir) : Path.GetFileName(verDir);
                    string ch = doc.RootElement.TryGetProperty("channel", out var cEl) ? cEl.GetString() ?? "Release" : "Release";

                    var mods = new List<EditorModule>();
                    if (File.Exists(modulesPath))
                    {
                        var parsed = JsonSerializer.Deserialize<List<EditorModule>>(File.ReadAllText(modulesPath), JsonOpts);
                        if (parsed is not null) mods.AddRange(parsed);
                    }
                    list.Add(new EditorInstall(ver, ch, verDir, mods));
                }
            }

            if (list.Count == 0)
                list.Add(new EditorInstall("1.1.0", "Workspace", virgoRoot, []));

            return list;
        }

        public static IReadOnlyList<DiscoveredProject> ScanProjects(string searchRoot)
        {
            var projects = new List<DiscoveredProject>();
            if (!Directory.Exists(searchRoot)) return projects;

            foreach (var dir in Directory.EnumerateDirectories(searchRoot))
            {
                TryAddProject(dir, projects);
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    TryAddProject(sub, projects);
            }
            return projects.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private static void TryAddProject(string dir, List<DiscoveredProject> list)
        {
            string manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath)) return;

            try
            {
                var dto = JsonSerializer.Deserialize<ManifestDto>(File.ReadAllText(manifestPath), JsonOpts);
                if (dto is null) return;
                string csproj = Path.Combine(dir, dto.BuildProject);
                string exe = Path.Combine(dir, "bin", "Debug", "net8.0", $"{dto.ExecutableName}.exe");
                if (!File.Exists(exe))
                    exe = Path.Combine(dir, "bin", "Debug", "net8.0", "Data", "Managed", $"{dto.ExecutableName}.exe");

                list.Add(new DiscoveredProject(
                    dto.Name, dto.Codename, dto.Version, dto.EngineVersion,
                    dir, manifestPath, csproj, exe,
                    dto.EnablePhysics3D, dto.EnableLuaScripting));
            }
            catch
            {
                // Ignore malformed manifest files during scan
            }
        }

        public static string CreateProject(string parentDirectory, string projectName, string codename, string virgoRoot, string engineVersion)
        {
            string safeFolder = string.Concat(projectName.Where(c => char.IsLetterOrDigit(c) || c is '_' or '-'));
            if (string.IsNullOrWhiteSpace(safeFolder)) safeFolder = "NewVirgoGame";

            string projectDir = Path.Combine(parentDirectory, safeFolder);
            Directory.CreateDirectory(projectDir);
            Directory.CreateDirectory(Path.Combine(projectDir, "Assets"));
            Directory.CreateDirectory(Path.Combine(projectDir, "Scripts"));

            var manifest = new ManifestDto
            {
                Name = projectName,
                Codename = codename,
                ExecutableName = safeFolder,
                Version = "1.0.0",
                EngineVersion = engineVersion,
                BuildProject = $"{safeFolder}.csproj"
            };
            File.WriteAllText(Path.Combine(projectDir, "manifest.json"), JsonSerializer.Serialize(manifest, JsonOpts));

            string engineCsprojRel = Path.GetRelativePath(projectDir, Path.Combine(virgoRoot, "Engine", "Source", "Virgo.Engine.csproj"));
            File.WriteAllText(Path.Combine(projectDir, $"{safeFolder}.csproj"), $"""
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RootNamespace>{safeFolder}</RootNamespace>
    <AssemblyName>{safeFolder}</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{engineCsprojRel}" />
  </ItemGroup>
</Project>
""");

            File.WriteAllText(Path.Combine(projectDir, "Game.cs"), $$"""
using Microsoft.Xna.Framework;
using Virgo.Runtime;
using VirgoEngine;

namespace {{safeFolder}};

public sealed class {{safeFolder}}Game : VirgoRuntimeApplication
{
    protected override void UpdateFrame(GameTime gameTime) => Time.Update(gameTime);
    protected override void DrawFrame(GameTime gameTime) => GraphicsDevice.Clear(new Color(20, 22, 30));
}

public static class Program
{
    public static void Main()
    {
        using var game = new {{safeFolder}}Game();
        game.Run();
    }
}
""");
            return projectDir;
        }
    }

    private sealed class ProjectHomeForm : Form
    {
        private readonly string _virgoRoot;
        private readonly ListBox _projectList = new() { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10f) };
        private readonly ListBox _installList = new() { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10f) };
        private readonly Label _detailsLabel = new() { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5f), Padding = new Padding(8) };
        private string _projectsRoot;
        private IReadOnlyList<DiscoveredProject> _projects = [];
        private IReadOnlyList<EditorInstall> _installs = [];

        public ProjectHomeForm(string virgoRoot)
        {
            _virgoRoot = virgoRoot;
            _projectsRoot = Path.GetFullPath(Path.Combine(virgoRoot, "..", "Project"));
            if (!Directory.Exists(_projectsRoot)) _projectsRoot = virgoRoot;

            Text = "Virgo ProjectHome";
            Size = new Size(920, 580);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 26, 32);
            ForeColor = Color.FromArgb(232, 236, 242);

            var tabs = new TabControl { Dock = DockStyle.Fill };
            var projectsTab = new TabPage("Projects") { BackColor = BackColor, ForeColor = ForeColor };
            var installsTab = new TabPage("Installs (Editors)") { BackColor = BackColor, ForeColor = ForeColor };

            var split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 420 };
            _projectList.BackColor = Color.FromArgb(32, 35, 44);
            _projectList.ForeColor = ForeColor;
            _projectList.SelectedIndexChanged += (_, _) => UpdateSelectionDetails();
            split.Panel1.Controls.Add(_projectList);

            var rightPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
            var btnBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 92, FlowDirection = FlowDirection.LeftToRight };
            btnBar.Controls.Add(MakeButton("Launch Game", (_, _) => LaunchSelectedGame()));
            btnBar.Controls.Add(MakeButton("Open Virgo Editor", (_, _) => LaunchEditor()));
            btnBar.Controls.Add(MakeButton("Export Windows", (_, _) => ExportSelected()));
            btnBar.Controls.Add(MakeButton("New Project...", (_, _) => CreateNewProject()));
            btnBar.Controls.Add(MakeButton("Refresh", (_, _) => RefreshData()));
            rightPanel.Controls.Add(_detailsLabel);
            rightPanel.Controls.Add(btnBar);
            split.Panel2.Controls.Add(rightPanel);
            projectsTab.Controls.Add(split);

            _installList.BackColor = Color.FromArgb(32, 35, 44);
            _installList.ForeColor = ForeColor;
            installsTab.Controls.Add(_installList);

            tabs.TabPages.Add(projectsTab);
            tabs.TabPages.Add(installsTab);
            Controls.Add(tabs);

            RefreshData();
        }

        private Button MakeButton(string text, EventHandler onClick)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(52, 86, 138),
                ForeColor = Color.White,
                Padding = new Padding(8, 5, 8, 5),
                Margin = new Padding(4)
            };
            b.Click += onClick;
            return b;
        }

        private void RefreshData()
        {
            _installs = ProjectHomeService.DiscoverInstalls(_virgoRoot);
            _installList.Items.Clear();
            foreach (var inst in _installs)
            {
                string mods = string.Join(", ", inst.Modules.Where(m => m.Installed).Select(m => m.Id));
                _installList.Items.Add($"Virgo {inst.Version} ({inst.Channel})  -  Modules: [{mods}]");
            }

            _projects = ProjectHomeService.ScanProjects(_projectsRoot);
            _projectList.Items.Clear();
            foreach (var p in _projects)
                _projectList.Items.Add($"{p.Name}  (v{p.Version} | Engine {p.EngineVersion})");

            if (_projects.Count > 0) _projectList.SelectedIndex = 0;
            else UpdateSelectionDetails();
        }

        private void UpdateSelectionDetails()
        {
            if (_projectList.SelectedIndex < 0 || _projectList.SelectedIndex >= _projects.Count)
            {
                _detailsLabel.Text = $"No project selected.\nScan folder: {_projectsRoot}";
                return;
            }

            var p = _projects[_projectList.SelectedIndex];
            _detailsLabel.Text =
                $"Name: {p.Name} ({p.Codename})\n" +
                $"Version: {p.Version}\n" +
                $"Target Engine: Virgo {p.EngineVersion}\n" +
                $"Folder: {p.DirectoryPath}\n" +
                $"Build Project: {Path.GetFileName(p.BuildProjectPath)}\n" +
                $"Physics 3D (Jolt): {(p.EnablePhysics3D ? "ON" : "OFF")}\n" +
                $"Lua 5.5 Scripting: {(p.EnableLuaScripting ? "ON" : "OFF")}";
        }

        private void LaunchSelectedGame()
        {
            if (_projectList.SelectedIndex < 0 || _projectList.SelectedIndex >= _projects.Count) return;
            var p = _projects[_projectList.SelectedIndex];
            if (File.Exists(p.ExecutablePath))
            {
                Process.Start(new ProcessStartInfo(p.ExecutablePath) { WorkingDirectory = Path.GetDirectoryName(p.ExecutablePath)! });
            }
            else if (File.Exists(p.BuildProjectPath))
            {
                Process.Start(new ProcessStartInfo("dotnet", $"run --project \"{p.BuildProjectPath}\"") { WorkingDirectory = p.DirectoryPath });
            }
        }

        private void LaunchEditor()
        {
            string editorProj = Path.Combine(_virgoRoot, "Virgo.csproj");
            if (File.Exists(editorProj))
                Process.Start(new ProcessStartInfo("dotnet", $"run --project \"{editorProj}\"") { WorkingDirectory = _virgoRoot });
        }

        private void ExportSelected()
        {
            if (_projectList.SelectedIndex < 0 || _projectList.SelectedIndex >= _projects.Count) return;
            var p = _projects[_projectList.SelectedIndex];
            string exportScript = Path.Combine(_virgoRoot, "Tools", "export-game.ps1");
            if (File.Exists(exportScript))
                Process.Start(new ProcessStartInfo("powershell", $"-ExecutionPolicy Bypass -File \"{exportScript}\" -Manifest \"{p.ManifestPath}\" -Platform Windows") { WorkingDirectory = _virgoRoot });
        }

        private void CreateNewProject()
        {
            string name = $"VirgoGame_{DateTime.Now:HHmmss}";
            string engineVer = _installs.FirstOrDefault()?.Version ?? "1.1.0";
            ProjectHomeService.CreateProject(_projectsRoot, name, name, _virgoRoot, engineVer);
            RefreshData();
        }
    }
}
