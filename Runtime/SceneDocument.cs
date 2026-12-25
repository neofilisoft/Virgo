using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;

namespace Virgo.Runtime;

public enum SceneMode { TwoD, ThreeD }

public sealed class SceneDocument
{
    public string Name { get; set; } = "Untitled Scene";
    public SceneMode Mode { get; set; } = SceneMode.TwoD;
    public int GridWidth { get; set; } = 32;
    public int GridHeight { get; set; } = 18;
    public List<SceneObject> Objects { get; set; } = [];

    public static SceneDocument Load(string path) => JsonSerializer.Deserialize<SceneDocument>(File.ReadAllText(path), Options()) ?? new();
    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Options()));
    private static JsonSerializerOptions Options() => new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
}

public sealed class SceneObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "Object";
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public string Kind { get; set; } = "Sprite2D";
    public string ColorHex { get; set; } = "#70B7FF";
    [JsonIgnore] public Vector3 Position => new(X, Y, Z);
}
