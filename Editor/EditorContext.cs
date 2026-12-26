using System.Text.Json;
using Microsoft.Xna.Framework;
using Virgo.Runtime;

namespace Virgo.Editor;

public enum PlayState { Editing, Playing, Paused }

/// <summary>Owns editor and play-session state. The runtime receives an independent scene snapshot.</summary>
public sealed class EditorContext
{
    private static readonly JsonSerializerOptions CopyOptions = new() { IncludeFields = true };
    private SceneDocument? _editSnapshot;

    public RuntimeHost Runtime { get; }
    public PlayState State { get; private set; } = PlayState.Editing;
    public bool IsPlaying => State == PlayState.Playing;
    public bool IsPaused => State == PlayState.Paused;

    public EditorContext(RuntimeHost? runtime = null) => Runtime = runtime ?? new RuntimeHost();

    public void Play(SceneDocument editScene)
    {
        if (State != PlayState.Editing) return;
        _editSnapshot = Clone(editScene);
        Runtime.LoadScene(ToRuntimeScene(_editSnapshot));
        State = PlayState.Playing;
    }

    public void Pause()
    {
        if (State == PlayState.Playing) State = PlayState.Paused;
    }

    public void Resume()
    {
        if (State == PlayState.Paused) State = PlayState.Playing;
    }

    public void Stop()
    {
        if (State == PlayState.Editing || _editSnapshot is null) return;
        Runtime.LoadScene(ToRuntimeScene(_editSnapshot));
        State = PlayState.Editing;
        _editSnapshot = null;
    }

    public void Update(GameTime elapsed)
    {
        if (State == PlayState.Playing) Runtime.Update(elapsed);
    }

    public SceneDocument RestoreEditSnapshot()
        => _editSnapshot is null ? throw new InvalidOperationException("There is no active play session.") : Clone(_editSnapshot);

    private static SceneDocument Clone(SceneDocument scene)
        => JsonSerializer.Deserialize<SceneDocument>(JsonSerializer.Serialize(scene, CopyOptions), CopyOptions)
            ?? throw new InvalidDataException("Could not copy editor scene.");

    private static VirgoScene ToRuntimeScene(SceneDocument scene)
    {
        var result = new VirgoScene
        {
            Name = scene.Name,
            Nodes = scene.Objects.Select(item => new SceneNode
            {
                Id = item.Id,
                ParentId = item.ParentId,
                Name = item.Name,
                Kind = item.Kind,
                Position = new Vector3(item.X, item.Y, item.Z)
            }).ToList()
        };
        result.Validate();
        return result;
    }
}
