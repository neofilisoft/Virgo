using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Diagnostics;
using Virgo.Core.ECS;
using Virgo.Runtime;

namespace Virgo.Editor;

/// <summary>First editor shell: keyboard-driven scene editing, grid view, 2D/3D mode toggle, JSON scene save/load.</summary>
public sealed class VirgoEditor : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private ImGuiEditorShell _ui = null!;
    private readonly EditorContext _editorContext = new();
    private KeyboardState _previous;
    private SceneDocument _scene = new();
    private int _selected;
    private readonly World _world = new();
    private readonly MovementSystem _movement = new();
    private long _frameCount;
    private long _fpsWindowStart;
    private int _fps;
    private double _updateMilliseconds, _drawMilliseconds;

    public VirgoEditor()
    {
        _graphics = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1280, PreferredBackBufferHeight = 800 };
        Content.RootDirectory = "Content"; IsMouseVisible = true; Window.Title = "Virgo Editor";
    }

    protected override void Initialize()
    {
        base.Initialize();
    }

    protected override void LoadContent()
    {
        _ui = new ImGuiEditorShell(this, _editorContext);
    }

    protected override void UnloadContent()
    {
        _ui?.Dispose();
        base.UnloadContent();
    }

    protected override void Update(GameTime gameTime)
    {
        var updateStart = Stopwatch.GetTimestamp();
        var k = Keyboard.GetState();
        _frameCount++; var now = Environment.TickCount64;
        if (now - _fpsWindowStart >= 500) { _fps = (int)Math.Round(_frameCount * 1000d / Math.Max(1, now - _fpsWindowStart)); _frameCount = 0; _fpsWindowStart = now; }
        if (Pressed(k, Keys.Escape))
        {
            if (_editorContext.State != PlayState.Editing) _editorContext.Stop();
            else if (!_ui.WantsKeyboard) Exit();
        }
        else if (!_ui.WantsKeyboard)
        {
            if (Pressed(k, Keys.N)) AddObject();
            if (Pressed(k, Keys.Delete) && _scene.Objects.Count > 0) { _selected = Math.Clamp(_selected, 0, _scene.Objects.Count - 1); _scene.Objects.RemoveAt(_selected); _selected = Math.Clamp(_selected, 0, Math.Max(0, _scene.Objects.Count - 1)); }
            if (Pressed(k, Keys.Right)) MoveSelected(1, 0, 0);
            if (Pressed(k, Keys.Left)) MoveSelected(-1, 0, 0);
            if (Pressed(k, Keys.Up)) MoveSelected(0, -1, 0);
            if (Pressed(k, Keys.Down)) MoveSelected(0, 1, 0);
            if (Pressed(k, Keys.PageUp)) MoveSelected(0, 0, 1);
            if (Pressed(k, Keys.PageDown)) MoveSelected(0, 0, -1);
            if (k.IsKeyDown(Keys.LeftControl) && Pressed(k, Keys.S)) SaveScene();
            if (k.IsKeyDown(Keys.LeftControl) && Pressed(k, Keys.O)) LoadScene();
        }
        _editorContext.Update(gameTime);
        _movement.Update(_world, (float)gameTime.ElapsedGameTime.TotalSeconds);
        _previous = k; _updateMilliseconds = Stopwatch.GetElapsedTime(updateStart).TotalMilliseconds; base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        var drawStart = Stopwatch.GetTimestamp();
        GraphicsDevice.Clear(new Color(20, 22, 27));
        _ui.Draw(gameTime, _scene, ref _selected, AddObject, SaveScene, LoadScene, Exit, _updateMilliseconds, _drawMilliseconds, _fps);
        _drawMilliseconds = Stopwatch.GetElapsedTime(drawStart).TotalMilliseconds;
        base.Draw(gameTime);
    }

    private void AddObject()
    {
        _selected = Math.Clamp(_selected, 0, Math.Max(0, _scene.Objects.Count - 1));
        _scene.Objects.Add(new SceneObject { Name = $"Object {_scene.Objects.Count + 1}", ParentId = _scene.Objects.Count == 0 ? null : _scene.Objects[_selected].Id, X = 4 + _scene.Objects.Count % 12, Y = 4, Kind = _scene.Mode == SceneMode.TwoD ? "Sprite2D" : "Mesh3D" });
        _selected = _scene.Objects.Count - 1;
    }
    private void MoveSelected(int x, int y, int z)
    {
        if (_scene.Objects.Count == 0) return;
        _selected = Math.Clamp(_selected, 0, _scene.Objects.Count - 1);
        var o = _scene.Objects[_selected];
        o.X += x; o.Y += y; o.Z += z; _scene.Objects[_selected] = o;
    }
    private void SaveScene()
    {
        try { _scene.Save(Path.Combine(Environment.CurrentDirectory, "scene.json")); _ui?.SetStatus("Saved scene.json"); }
        catch (Exception ex) { _ui?.SetStatus($"Save failed: {ex.Message}"); }
    }
    private void LoadScene()
    {
        try { var path = Path.Combine(Environment.CurrentDirectory, "scene.json"); _scene = File.Exists(path) ? SceneDocument.Load(path) : new(); _selected = 0; _ui?.SetStatus("Loaded scene.json"); }
        catch (Exception ex) { _ui?.SetStatus($"Open failed: {ex.Message}"); }
    }
    private bool Pressed(KeyboardState current, Keys key) => current.IsKeyDown(key) && !_previous.IsKeyDown(key);
}
