using System.Globalization;
using System.Text;
using Virgo.Framework;

namespace Virgo.Core.Config;

public sealed class EngineConfigIni
{
    public const int CurrentConfigVersion = 2;
    public int ConfigVersion { get; set; } = CurrentConfigVersion;
    public int ResolutionWidth { get; set; } = 1920;
    public int ResolutionHeight { get; set; } = 1080;
    public bool Fullscreen { get; set; }
    public int RefreshRateHz { get; set; } = 60;
    public bool VSync { get; set; } = true;
    public string AntiAlias { get; set; } = "OFF";
    public int FrameRateLimit { get; set; }
    public string TextureQuality { get; set; } = "High";
    public string ShadowQuality { get; set; } = "High";
    public float MasterVolume { get; set; } = 1.0f;
    public float MusicVolume { get; set; } = 1.0f;
    public float VoiceVolume { get; set; } = 1.0f;

    public static EngineConfigIni LoadOrCreate(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            var created = new EngineConfigIni();
            created.Save(fullPath);
            return created;
        }

        var cfg = new EngineConfigIni();
        string section = string.Empty;
        foreach (var rawLine in File.ReadAllLines(fullPath, Encoding.UTF8))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#') || line.StartsWith(';'))
                continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();

            if (key.Equals("ConfigVersion", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int ver))
                cfg.ConfigVersion = ver;
            else if (section.Equals("DisplayOption", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("Resolution", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = val.Split('x', 'X');
                    if (parts.Length == 2 &&
                        int.TryParse(parts[0], out int w) &&
                        int.TryParse(parts[1], out int h) &&
                        w >= 320 && h >= 200)
                    {
                        cfg.ResolutionWidth = w;
                        cfg.ResolutionHeight = h;
                    }
                }
                else if (key.Equals("WindowMode", StringComparison.OrdinalIgnoreCase))
                    cfg.Fullscreen = val.Equals("Fullscreen", StringComparison.OrdinalIgnoreCase);
                else if (key.Equals("RefreshRateHz", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int hz))
                    cfg.RefreshRateHz = hz;
                else if (key.Equals("VSync", StringComparison.OrdinalIgnoreCase))
                    cfg.VSync = val.Equals("ON", StringComparison.OrdinalIgnoreCase) || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
            else if (section.Equals("GraphicsOption", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("AntiAlias", StringComparison.OrdinalIgnoreCase)) cfg.AntiAlias = val;
                else if (key.Equals("FrameRateLimit", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int lim)) cfg.FrameRateLimit = lim;
                else if (key.Equals("TextureQuality", StringComparison.OrdinalIgnoreCase)) cfg.TextureQuality = val;
                else if (key.Equals("ShadowQuality", StringComparison.OrdinalIgnoreCase)) cfg.ShadowQuality = val;
            }
            else if (section.Equals("AudioOption", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("MasterVolume", StringComparison.OrdinalIgnoreCase) &&
                    float.TryParse(val, CultureInfo.InvariantCulture, out float mv))
                {
                    cfg.MasterVolume = NormalizeVolume(mv, cfg.ConfigVersion);
                }
                else if (key.Equals("MusicVolume", StringComparison.OrdinalIgnoreCase) &&
                    float.TryParse(val, CultureInfo.InvariantCulture, out float mus))
                {
                    cfg.MusicVolume = NormalizeVolume(mus, cfg.ConfigVersion);
                }
                else if (key.Equals("VoiceVolume", StringComparison.OrdinalIgnoreCase) &&
                    float.TryParse(val, CultureInfo.InvariantCulture, out float vv))
                {
                    cfg.VoiceVolume = NormalizeVolume(vv, cfg.ConfigVersion);
                }
            }
        }
        cfg.ConfigVersion = CurrentConfigVersion;
        return cfg;
    }

    private static float NormalizeVolume(float raw, int version)
    {
        if (!float.IsFinite(raw)) return 1.0f;
        // Legacy ConfigVersion 1 stored volumes on a 0..10 scale.
        float normalized = version <= 1 ? raw / 10f : raw;
        return Math.Clamp(normalized, 0f, 1f);
    }

    public void Save(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine($"ConfigVersion={CurrentConfigVersion}");
        sb.AppendLine();
        sb.AppendLine("[DisplayOption]");
        sb.AppendLine($"Resolution={ResolutionWidth}x{ResolutionHeight}");
        sb.AppendLine($"WindowMode={(Fullscreen ? "Fullscreen" : "Windowed")}");
        sb.AppendLine($"RefreshRateHz={RefreshRateHz}");
        sb.AppendLine($"VSync={(VSync ? "ON" : "OFF")}");
        sb.AppendLine();
        sb.AppendLine("[GraphicsOption]");
        sb.AppendLine($"AntiAlias={AntiAlias}");
        sb.AppendLine($"FrameRateLimit={FrameRateLimit}");
        sb.AppendLine($"TextureQuality={TextureQuality}");
        sb.AppendLine($"ShadowQuality={ShadowQuality}");
        sb.AppendLine();
        sb.AppendLine("[AudioOption]");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"MasterVolume={Math.Clamp(MasterVolume, 0f, 1f):0.###}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"MusicVolume={Math.Clamp(MusicVolume, 0f, 1f):0.###}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"VoiceVolume={Math.Clamp(VoiceVolume, 0f, 1f):0.###}"));

        var temp = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, sb.ToString(), Encoding.UTF8);
        File.Move(temp, fullPath, overwrite: true);
    }

    public DisplaySettings ToDisplaySettings(bool allowUserResizing = true)
    {
        var aa = AntiAlias.ToUpperInvariant() switch
        {
            "MSAA4" or "MSAAX4" or "ON" => new AntiAliasingSettings(AntiAliasingMode.Msaa, 4),
            "MSAA8" or "MSAAX8" => new AntiAliasingSettings(AntiAliasingMode.Msaa, 8),
            _ => new AntiAliasingSettings(AntiAliasingMode.None, 0)
        };
        return new DisplaySettings(
            Width: ResolutionWidth,
            Height: ResolutionHeight,
            VSync: VSync,
            Fullscreen: Fullscreen,
            MultiSampling: aa.Mode == AntiAliasingMode.Msaa,
            AllowUserResizing: allowUserResizing,
            AntiAliasing: aa);
    }
}
