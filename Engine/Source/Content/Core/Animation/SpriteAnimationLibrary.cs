using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Virgo.Core.Assets;

namespace Virgo.Core.Animation;

public sealed record SpriteAnimationEntry(
    SpriteClip Clip,
    Texture2D Texture,
    int FrameWidth,
    int FrameHeight);

/// <summary>Loads sprite sheet clips from JSON manifests (e.g. animations.json) into Virgo SpriteClip instances.</summary>
public sealed class SpriteAnimationLibrary
{
    private readonly Dictionary<string, SpriteAnimationEntry> _clips = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, SpriteAnimationEntry> Clips => _clips;

    public static string MakeKey(string id, string clipName) => $"{id}:{clipName}";

    public void LoadFromManifest(string manifestPath, string assetsRoot, AssetLoader loader)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(assetsRoot);
        ArgumentNullException.ThrowIfNull(loader);

        var json = File.ReadAllText(manifestPath);
        LoadFromManifestData(json, sheetRel =>
        {
            var full = Path.GetFullPath(Path.Combine(assetsRoot, sheetRel));
            return File.Exists(full) ? loader.LoadTexture(full) : null;
        });
    }

    public void LoadFromArchive(ResourceArchive archive, string manifestRelativePath, AssetLoader loader)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestRelativePath);
        ArgumentNullException.ThrowIfNull(loader);

        var jsonBytes = archive.ReadBytes(manifestRelativePath);
        var json = System.Text.Encoding.UTF8.GetString(jsonBytes);
        LoadFromManifestData(json, sheetRel =>
        {
            string normalized = sheetRel.Replace('\\', '/');
            if (!archive.Entries.ContainsKey(normalized)) return null;
            return loader.LoadTextureFromBytes(archive.ReadBytes(normalized));
        });
    }

    private void LoadFromManifestData(string json, Func<string, Texture2D?> loadSheetTexture)
    {
        var manifest = JsonSerializer.Deserialize<AnimationManifest>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidDataException("Failed to parse animation manifest.");

        var textureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in manifest.Animations)
        {
            if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Clip) || string.IsNullOrWhiteSpace(item.Sheet))
                continue;

            string keySheet = item.Sheet.Replace('\\', '/');
            if (!textureCache.TryGetValue(keySheet, out var texture))
            {
                var loaded = loadSheetTexture(keySheet);
                if (loaded is null) continue;
                texture = loaded;
                textureCache[keySheet] = texture;
            }

            int frameW = Math.Max(1, item.FrameW);
            int frameH = Math.Max(1, item.FrameH);
            int cols = Math.Max(1, item.AtlasColumns > 0 ? item.AtlasColumns : texture.Width / frameW);
            int frameCount = Math.Max(1, item.Frames);
            float fps = item.Fps > 0 ? item.Fps : 8f;
            float frameDuration = 1f / fps;

            var frames = new List<SpriteFrame>(frameCount);
            for (int i = 0; i < frameCount; i++)
            {
                int col = i % cols;
                int row = i / cols;
                var rect = new Rectangle(col * frameW, row * frameH, frameW, frameH);
                frames.Add(new SpriteFrame(rect, frameDuration));
            }

            var key = MakeKey(item.Id, item.Clip);
            var clip = new SpriteClip
            {
                Name = key,
                Frames = frames,
                Loop = item.Loop
            };

            _clips[key] = new SpriteAnimationEntry(clip, texture, frameW, frameH);
        }
    }

    public bool TryGet(string id, string clipName, out SpriteAnimationEntry entry) =>
        _clips.TryGetValue(MakeKey(id, clipName), out entry!);

    private sealed class AnimationManifest
    {
        public List<AnimationItem> Animations { get; set; } = [];
    }

    private sealed class AnimationItem
    {
        public string Id { get; set; } = string.Empty;
        public string Clip { get; set; } = string.Empty;
        public string Sheet { get; set; } = string.Empty;
        [JsonPropertyName("frame_w")] public int FrameW { get; set; }
        [JsonPropertyName("frame_h")] public int FrameH { get; set; }
        public int Frames { get; set; }
        public float Fps { get; set; }
        public bool Loop { get; set; } = true;
        [JsonPropertyName("atlas_columns")] public int AtlasColumns { get; set; }
    }
}
