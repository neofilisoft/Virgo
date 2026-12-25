using System.Globalization;
using Microsoft.Xna.Framework;

namespace Virgo.Core;

public static class MathUtils
{
    public static float MoveTowards(float current, float target, float maxDelta)
    {
        if (MathF.Abs(target - current) <= maxDelta) return target;
        return current + MathF.CopySign(maxDelta, target - current);
    }

    public static float Damp(float current, float target, float lambda, float deltaSeconds)
    {
        if (lambda <= 0f || deltaSeconds <= 0f) return target;
        return MathHelper.Lerp(current, target, 1f - MathF.Exp(-lambda * deltaSeconds));
    }

    public static Vector3 Damp(Vector3 current, Vector3 target, float lambda, float deltaSeconds)
    {
        if (lambda <= 0f || deltaSeconds <= 0f) return target;
        return Vector3.Lerp(current, target, 1f - MathF.Exp(-lambda * deltaSeconds));
    }

    public static float Remap(float value, float inMin, float inMax, float outMin, float outMax)
    {
        if (MathF.Abs(inMax - inMin) < 1e-6f) return outMin;
        float t = MathHelper.Clamp((value - inMin) / (inMax - inMin), 0f, 1f);
        return MathHelper.Lerp(outMin, outMax, t);
    }

    public static bool IsFinite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);
    public static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}

public static class ColorUtils
{
    public static Color FromHex(string hex, Color? fallback = null)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback ?? Color.White;
        var span = hex.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '#') span = span[1..];
        if (span.Length == 6 && uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
            return new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, (byte)255);
        if (span.Length == 8 && uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgba))
            return new Color((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);
        return fallback ?? Color.White;
    }

    public static string ToHex(Color color, bool includeAlpha = true) =>
        includeAlpha
            ? $"#{color.R:X2}{color.G:X2}{color.B:X2}{color.A:X2}"
            : $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}

public static class PathUtils
{
    public static string ResolveContainedPath(string rootDirectory, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            throw new ArgumentException("Path must be non-empty and relative.", nameof(relativePath));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));
        var full = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Resolved path escapes the allowed root directory.");
        return full;
    }
}

public static class CollectionUtils
{
    public static void SwapRemoveAt<T>(IList<T> list, int index)
    {
        ArgumentNullException.ThrowIfNull(list);
        int last = list.Count - 1;
        if ((uint)index > (uint)last) throw new ArgumentOutOfRangeException(nameof(index));
        if (index != last) list[index] = list[last];
        list.RemoveAt(last);
    }
}
