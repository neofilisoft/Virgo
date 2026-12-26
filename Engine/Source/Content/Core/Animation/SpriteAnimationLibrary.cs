using System.Buffers.Binary;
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

    /// <summary>Loads binary DTAS .asset animation clips paired with sprites/{id}/{clip}_sheet.png from disk.</summary>
    public void LoadFromAssetDirectory(string animationDir, string assetsRoot, AssetLoader loader)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(animationDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(assetsRoot);
        ArgumentNullException.ThrowIfNull(loader);
        if (!Directory.Exists(animationDir)) return;

        var textureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(animationDir, "*.asset", SearchOption.TopDirectoryOnly))
        {
            if (!TrySplitAssetName(Path.GetFileNameWithoutExtension(file), out var id, out var clipName))
                continue;

            string sheetRel = $"sprites/{id}/{clipName}_sheet.png";
            if (!textureCache.TryGetValue(sheetRel, out var texture))
            {
                string fullSheet = Path.Combine(assetsRoot, sheetRel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(fullSheet)) continue;
                texture = loader.LoadTexture(fullSheet);
                textureCache[sheetRel] = texture;
            }

            RegisterDtasClip(id, clipName, File.ReadAllBytes(file), texture);
        }
    }

    /// <summary>Loads binary DTAS .asset animation clips paired with sprites/{id}/{clip}_sheet.png from a packed ResourceArchive.</summary>
    public void LoadFromArchiveAssets(ResourceArchive archive, AssetLoader loader)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(loader);

        var textureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries.Values)
        {
            if (!entry.RelativePath.StartsWith("animation/", StringComparison.OrdinalIgnoreCase) ||
                !entry.RelativePath.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var stem = Path.GetFileNameWithoutExtension(entry.RelativePath);
            if (!TrySplitAssetName(stem, out var id, out var clipName))
                continue;

            string sheetRel = $"sprites/{id}/{clipName}_sheet.png";
            if (!textureCache.TryGetValue(sheetRel, out var texture))
            {
                if (!archive.Entries.ContainsKey(sheetRel)) continue;
                texture = loader.LoadTextureFromBytes(archive.ReadBytes(sheetRel));
                textureCache[sheetRel] = texture;
            }

            RegisterDtasClip(id, clipName, archive.ReadBytes(entry.RelativePath), texture);
        }
    }

    private static bool TrySplitAssetName(string stem, out string id, out string clipName)
    {
        int sep = stem.LastIndexOf('_');
        if (sep <= 0 || sep >= stem.Length - 1)
        {
            id = string.Empty;
            clipName = string.Empty;
            return false;
        }
        id = stem[..sep];
        clipName = stem[(sep + 1)..];
        return true;
    }

    private void RegisterDtasClip(string id, string clipName, ReadOnlySpan<byte> data, Texture2D texture)
    {
        if (data.Length < 44 || data[0] != (byte)'D' || data[1] != (byte)'T' || data[2] != (byte)'A' || data[3] != (byte)'S')
            return;

        int frameW = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(data.Slice(20, 4)));
        int frameH = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(data.Slice(24, 4)));
        float fps = BinaryPrimitives.ReadSingleLittleEndian(data.Slice(28, 4));
        if (!float.IsFinite(fps) || fps <= 0f) fps = 8f;
        bool loop = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(32, 4)) != 0;
        int frameCount = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(data.Slice(40, 4)));
        int cols = Math.Max(1, texture.Width / frameW);
        float frameDuration = 1f / fps;

        var frames = new List<SpriteFrame>(frameCount);
        for (int i = 0; i < frameCount; i++)
        {
            int col = i % cols;
            int row = i / cols;
            frames.Add(new SpriteFrame(new Rectangle(col * frameW, row * frameH, frameW, frameH), frameDuration));
        }

        var key = MakeKey(id, clipName);
        var clip = new SpriteClip
        {
            Name = key,
            Frames = frames,
            Loop = loop
        };
        _clips[key] = new SpriteAnimationEntry(clip, texture, frameW, frameH);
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
