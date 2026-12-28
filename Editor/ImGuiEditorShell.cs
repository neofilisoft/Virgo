using ImGuiNET;
using Microsoft.Xna.Framework;
using MonoGame.ImGuiNet;
using Virgo.Core.Assets;
using Virgo.Runtime;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

namespace Virgo.Editor;

internal sealed class ImGuiEditorShell : IDisposable
{
    private readonly ImGuiRenderer _renderer;
    private readonly EditorContext _context;
    private readonly ViewportCamera _camera = new();
    private bool _fpsDisplay;
    private bool _showOutliner = true;
    private bool _showViewport = true;
    private bool _showInspector = true;
    private bool _showProject = true;
    private string _bottomTab = "Assets";
    private string _status = "Ready";
    private string _importPath = string.Empty;
    private readonly AssetRegistry _registry;
    private readonly List<string> _assets = [];

    public ImGuiEditorShell(Game game, EditorContext context)
    {
        _context = context;
        _renderer = new ImGuiRenderer(game);
        ImGui.StyleColorsDark();
        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        var fontPath = FindRoboto();
        if (fontPath is not null) io.Fonts.AddFontFromFileTTF(fontPath, 16f);
        _renderer.RebuildFontAtlas();
        _registry = new AssetRegistry(Environment.CurrentDirectory);
        try { _registry.LoadManifest(); }
        catch (Exception ex) { _status = $"Asset manifest: {ex.Message}"; }
        RefreshAssets();
    }

    public void Draw(GameTime gameTime, SceneDocument scene, ref int selected, Action addObject, Action save, Action open, Action exit, double updateMs, double drawMs, int fps)
    {
        _renderer.BeforeLayout(gameTime);
        var viewport = ImGui.GetMainViewport();
        ImGui.DockSpaceOverViewport(viewport, ImGuiDockNodeFlags.PassthruCentralNode);
        DrawMenu(scene, addObject, save, open, exit);
        DrawToolbar(scene, addObject, save);
        if (_showOutliner) DrawOutliner(scene, ref selected);
        if (_showViewport) DrawViewport(scene, ref selected, addObject);
        if (_showInspector) DrawInspector(scene, selected);
        DrawProject(updateMs, drawMs, fps);
        if (_fpsDisplay)
        {
            ImGui.SetNextWindowBgAlpha(0.7f);
            ImGui.SetNextWindowPos(new Vector2(viewport.Size.X - 120, 8), ImGuiCond.Always);
            ImGui.Begin("FPS", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoSavedSettings);
            ImGui.Text($"{fps} FPS");
            ImGui.End();
        }
        _renderer.AfterLayout();
    }

    public bool WantsKeyboard => ImGui.GetIO().WantCaptureKeyboard;
    public void SetStatus(string status) => _status = status;

    private void DrawMenu(SceneDocument scene, Action add, Action save, Action open, Action exit)
    {
        if (!ImGui.BeginMainMenuBar()) return;
        ImGui.TextColored(new Vector4(0.36f, 0.72f, 0.98f, 1f), "VIRGO");
        if (ImGui.BeginMenu("File"))
        {
            if (ImGui.MenuItem("New Scene")) { scene.Objects.Clear(); scene.Name = "Untitled Scene"; _status = "New scene"; }
            if (ImGui.MenuItem("Save", "Ctrl+S")) save();
            if (ImGui.MenuItem("Open", "Ctrl+O")) open();
            ImGui.Separator();
            if (ImGui.MenuItem("Exit")) exit();
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Scene"))
        {
            if (ImGui.MenuItem("Add Entity", "N")) add();
            if (ImGui.MenuItem("2D", null, scene.Mode == SceneMode.TwoD, true)) scene.Mode = SceneMode.TwoD;
            if (ImGui.MenuItem("3D", null, scene.Mode == SceneMode.ThreeD, true)) scene.Mode = SceneMode.ThreeD;
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Window"))
        {
            ImGui.MenuItem("Outliner", null, ref _showOutliner);
            ImGui.MenuItem("Scene / Game", null, ref _showViewport);
            ImGui.MenuItem("Inspector", null, ref _showInspector);
            if (ImGui.MenuItem("Project", null, _bottomTab == "Assets")) { _bottomTab = "Assets"; _showProject = true; }
            if (ImGui.MenuItem("Console", null, _bottomTab == "Console")) { _bottomTab = "Console"; _showProject = true; }
            if (ImGui.MenuItem("Profiler", null, _bottomTab == "Profiler")) { _bottomTab = "Profiler"; _showProject = true; }
            ImGui.MenuItem("FPS Display", "F7", ref _fpsDisplay);
            ImGui.Separator();
            if (ImGui.MenuItem("Restore Panel Visibility"))
            {
                _showOutliner = _showViewport = _showInspector = _showProject = true;
                _bottomTab = "Assets";
            }
            ImGui.EndMenu();
        }
        ImGui.EndMainMenuBar();
    }

    private void DrawToolbar(SceneDocument scene, Action add, Action save)
    {
        ImGui.SetNextWindowPos(new Vector2(0, ImGui.GetFrameHeight()), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(ImGui.GetMainViewport().Size.X, 42), ImGuiCond.Always);
        ImGui.Begin("Toolbar", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoDocking);
        if (ImGui.Button("Save")) save();
        ImGui.SameLine();
        if (ImGui.Button("Add Entity")) add();
        ImGui.SameLine();
        if (ImGui.Button(scene.Mode == SceneMode.TwoD ? "2D" : "3D")) scene.Mode = scene.Mode == SceneMode.TwoD ? SceneMode.ThreeD : SceneMode.TwoD;
        ImGui.SameLine(); ImGui.Separator(); ImGui.SameLine();
        if (_context.State == PlayState.Editing)
        {
            if (ImGui.Button("▶ Play")) { _context.Play(scene); _status = "Playing"; }
        }
        else
        {
            if (_context.IsPlaying && ImGui.Button("Ⅱ Pause")) { _context.Pause(); _status = "Paused"; }
            if (_context.IsPaused && ImGui.Button("▶ Resume")) { _context.Resume(); _status = "Playing"; }
            ImGui.SameLine();
            if (ImGui.Button("■ Stop")) { _context.Stop(); _status = "Stopped"; }
        }
        ImGui.SameLine(); ImGui.TextDisabled(_status);
        ImGui.End();
    }

    private void DrawOutliner(SceneDocument scene, ref int selected)
    {
        ImGui.SetNextWindowPos(new Vector2(0, 68), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(265, 480), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("Outliner", ref _showOutliner)) { ImGui.End(); return; }
        if (ImGui.Button("+ Entity")) scene.Objects.Add(new SceneObject { Name = $"Entity {scene.Objects.Count + 1}", X = 4, Y = 4, Kind = scene.Mode == SceneMode.TwoD ? "Sprite2D" : "Mesh3D" });
        ImGui.Separator();
        for (var i = 0; i < scene.Objects.Count; i++)
        {
            var label = $"{(scene.Objects[i].Kind == "Mesh3D" ? "◈" : "□")}  {scene.Objects[i].Name}##{i}";
            if (ImGui.Selectable(label, i == selected)) selected = i;
        }
        ImGui.End();
    }

    private void DrawViewport(SceneDocument scene, ref int selected, Action add)
    {
        ImGui.SetNextWindowPos(new Vector2(270, 68), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(720, 480), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("Scene / Game", ref _showViewport)) { ImGui.End(); return; }
        if (ImGui.BeginTabBar("ViewportTabs"))
        {
            if (ImGui.BeginTabItem("Scene"))
            {
                ImGui.TextDisabled($"{scene.Name}   |   {scene.Mode}   |   {scene.Objects.Count} entities");
                if (scene.Mode == SceneMode.ThreeD)
                {
                    var canvasOrigin = ImGui.GetCursorScreenPos();
                    var canvasSize = ImGui.GetContentRegionAvail();
                    _camera.Draw(scene, selected, canvasOrigin, canvasSize);
                    ImGui.Dummy(canvasSize);
                }
                else DrawGrid(scene, ref selected);
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Game"))
            {
                ImGui.TextDisabled(_context.IsPlaying || _context.IsPaused ? $"Runtime   |   {_context.Runtime.Scene.Nodes.Count} entities" : "Press Play to start the runtime scene");
                if (_context.IsPlaying || _context.IsPaused) DrawRuntimeGrid(_context.Runtime.Scene);
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        ImGui.End();
    }

    private static void DrawGrid(SceneDocument scene, ref int selected)
    {
        var origin = ImGui.GetCursorScreenPos();
        var size = ImGui.GetContentRegionAvail();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, 0xFF171A20);
        var step = 32f;
        for (var x = 0f; x < size.X; x += step) draw.AddLine(new Vector2(origin.X + x, origin.Y), new Vector2(origin.X + x, origin.Y + size.Y), 0xFF292D35);
        for (var y = 0f; y < size.Y; y += step) draw.AddLine(new Vector2(origin.X, origin.Y + y), new Vector2(origin.X + size.X, origin.Y + y), 0xFF292D35);
        for (var i = 0; i < scene.Objects.Count; i++)
        {
            var item = scene.Objects[i];
            var p = origin + new Vector2(item.X * step + 12, item.Y * step + 12);
            draw.AddRectFilled(p, p + new Vector2(22, 22), i == selected ? 0xFF66B8FF : 0xFF55A9E8, 3f);
            draw.AddText(p + new Vector2(0, 24), 0xFFFFFFFF, item.Name);
        }
        ImGui.Dummy(size);
    }

    private static void DrawRuntimeGrid(VirgoScene scene)
    {
        var origin = ImGui.GetCursorScreenPos();
        var size = ImGui.GetContentRegionAvail();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, 0xFF171A20);
        var step = 32f;
        foreach (var node in scene.Nodes)
        {
            var point = origin + new Vector2(node.Position.X * step + 12, node.Position.Y * step + 12);
            draw.AddRectFilled(point, point + new Vector2(22, 22), 0xFF68C58B, 3f);
            draw.AddText(point + new Vector2(0, 24), 0xFFFFFFFF, node.Name);
        }
        ImGui.Dummy(size);
    }

    private void DrawInspector(SceneDocument scene, int selected)
    {
        ImGui.SetNextWindowPos(new Vector2(ImGui.GetMainViewport().Size.X - 310, 68), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(310, 480), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("Inspector", ref _showInspector)) { ImGui.End(); return; }
        if (selected < 0 || selected >= scene.Objects.Count) ImGui.TextDisabled("Select an entity in the Outliner.");
        else
        {
            var item = scene.Objects[selected];
            ImGui.Text(item.Name); ImGui.Separator();
            ImGui.TextDisabled("Transform");
            var position = new Vector3(item.X, item.Y, item.Z);
            if (ImGui.DragFloat3("Position", ref position, 0.1f)) { item.X = position.X; item.Y = position.Y; item.Z = position.Z; }
            ImGui.TextDisabled("Entity");
            ImGui.Text($"Type    {item.Kind}");
            ImGui.Text($"ID      {item.Id.ToString()[..8]}");
        }
        ImGui.End();
    }

    private void DrawProject(double updateMs, double drawMs, int fps)
    {
        if (!_showProject) return;
        ImGui.SetNextWindowPos(new Vector2(0, ImGui.GetMainViewport().Size.Y - 235), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new Vector2(ImGui.GetMainViewport().Size.X, 210), ImGuiCond.FirstUseEver);
        if (!ImGui.Begin("Project", ref _showProject)) { ImGui.End(); return; }
        if (ImGui.Button("Assets")) _bottomTab = "Assets";
        ImGui.SameLine();
        if (ImGui.Button("Console")) _bottomTab = "Console";
        ImGui.SameLine();
        if (ImGui.Button("Profiler")) _bottomTab = "Profiler";
        ImGui.Separator();
        if (_bottomTab == "Assets")
        {
                ImGui.SetNextItemWidth(500);
                ImGui.InputText("Source file", ref _importPath, 1024);
                ImGui.SameLine();
                if (ImGui.Button("Import")) ImportAsset();
                ImGui.SameLine();
                if (ImGui.Button("Refresh")) RefreshAssets();
                ImGui.Separator();
                foreach (var asset in _assets) ImGui.Selectable(asset);
        }
        else if (_bottomTab == "Console") ImGui.TextUnformatted(_status);
        else { ImGui.Text($"FPS      {fps}"); ImGui.Text($"Update   {updateMs:0.00} ms"); ImGui.Text($"Draw     {drawMs:0.00} ms"); }
        ImGui.End();
    }

    private static string? FindRoboto()
    {
        var paths = new[] { Path.Combine(Environment.CurrentDirectory, "Assets", "Fonts", "Roboto-Regular.ttf"), Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "Roboto-Regular.ttf") };
        return paths.FirstOrDefault(File.Exists);
    }

    private void ImportAsset()
    {
        try
        {
            var record = _registry.Import(_importPath);
            _registry.SaveManifest();
            _status = $"Imported {record.RelativePath}";
            RefreshAssets();
        }
        catch (Exception ex) { _status = $"Import failed: {ex.Message}"; }
    }

    private void RefreshAssets()
    {
        var root = Path.Combine(Environment.CurrentDirectory, "Assets");
        _assets.Clear();
        if (!Directory.Exists(root)) return;
        var extensions = new HashSet<string>([".png", ".jpg", ".jpeg", ".obj", ".gltf", ".glb", ".fbx"], StringComparer.OrdinalIgnoreCase);
        _assets.AddRange(Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(path => extensions.Contains(Path.GetExtension(path)))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).Take(500));
    }

    public void Dispose() { }
}
