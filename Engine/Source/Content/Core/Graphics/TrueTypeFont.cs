using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Virgo.Core.Graphics;

public readonly record struct FontGlyph(Rectangle SourceRect, int AdvanceX, int OffsetX = 0);

/// <summary>Rasterizes a TrueType (.ttf/.otf) font into a smooth anti-aliased Texture2D atlas at runtime.</summary>
public sealed class TrueTypeFont : IDisposable
{
    private readonly Texture2D _atlas;
    private readonly Dictionary<char, FontGlyph> _glyphs = [];
    private readonly string? _fontPath;
    private bool _disposed;

    public int PixelHeight { get; }
    public int LineHeight { get; }
    public Texture2D Atlas => _atlas;

    private TrueTypeFont(Texture2D atlas, int pixelHeight, int lineHeight, Dictionary<char, FontGlyph> glyphs, string? fontPath)
    {
        _atlas = atlas;
        PixelHeight = pixelHeight;
        LineHeight = lineHeight;
        _glyphs = glyphs;
        _fontPath = fontPath;
    }

    public static TrueTypeFont LoadFromFile(GraphicsDevice device, string ttfPath, int pixelHeight = 20, string? familyNameOverride = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(ttfPath);
        if (pixelHeight < 8 || pixelHeight > 128)
            throw new ArgumentOutOfRangeException(nameof(pixelHeight));

        var fullPath = Path.GetFullPath(ttfPath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("TrueType font file not found.", fullPath);

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Runtime TTF rasterization currently requires Windows GDI.");

        return BuildAtlasWindows(device, fullPath, pixelHeight, familyNameOverride);
    }

    public bool TryGetGlyph(char ch, out FontGlyph glyph) =>
        _glyphs.TryGetValue(ch, out glyph) || _glyphs.TryGetValue('?', out glyph);

    public Vector2 MeasureString(string text, float scale = 1f)
    {
        if (string.IsNullOrEmpty(text)) return Vector2.Zero;
        float maxW = 0f;
        float lineW = 0f;
        int lines = 1;
        foreach (char ch in text)
        {
            if (ch == '\n')
            {
                maxW = MathF.Max(maxW, lineW);
                lineW = 0f;
                lines++;
                continue;
            }
            if (ch == '\r') continue;
            if (TryGetGlyph(ch, out var glyph))
                lineW += glyph.AdvanceX * scale;
        }
        maxW = MathF.Max(maxW, lineW);
        return new Vector2(maxW, lines * LineHeight * scale);
    }

    private static unsafe TrueTypeFont BuildAtlasWindows(GraphicsDevice device, string fullPath, int pixelHeight, string? familyOverride)
    {
        const uint frPrivate = 0x10;
        GdiNative.AddFontResourceExW(fullPath, frPrivate, 0);

        string faceName = !string.IsNullOrWhiteSpace(familyOverride)
            ? familyOverride
            : InferFaceName(fullPath);

        nint screenDc = GdiNative.GetDC(0);
        nint memDc = GdiNative.CreateCompatibleDC(screenDc);
        nint hFont = GdiNative.CreateFontW(
            -pixelHeight, 0, 0, 0, 500, 0, 0, 0,
            1, 0, 0, 4, 0, faceName);
        if (memDc == 0 || hFont == 0)
        {
            if (hFont != 0) GdiNative.DeleteObject(hFont);
            if (memDc != 0) GdiNative.DeleteDC(memDc);
            if (screenDc != 0) _ = GdiNative.ReleaseDC(0, screenDc);
            throw new InvalidOperationException($"Failed to initialize GDI font '{faceName}' from '{fullPath}'.");
        }
        nint oldFont = GdiNative.SelectObject(memDc, hFont);

        var glyphs = new Dictionary<char, FontGlyph>();
        const int atlasW = 1024;
        int cellPad = 4;
        int maxCellH = pixelHeight + 10;

        // Measure ASCII printable 32..126 + Thai block 0x0E01..0x0E5B
        var chars = new List<char>(200);
        for (int c = 32; c <= 126; c++) chars.Add((char)c);
        for (int c = 0x0E01; c <= 0x0E5B; c++) chars.Add((char)c);

        var widths = new Dictionary<char, int>(chars.Count);
        var cellWidths = new Dictionary<char, int>(chars.Count);
        int xCursor = cellPad;
        int yCursor = cellPad;
        foreach (char ch in chars)
        {
            GdiNative.SIZE sz = default;
            char chVal = ch;
            GdiNative.GetTextExtentPoint32W(memDc, &chVal, 1, &sz);

            bool isThaiMark = IsThaiCombiningMark(ch);
            int adv = isThaiMark ? 0 : Math.Max(4, sz.cx);
            int cellW = Math.Max(Math.Max(4, sz.cx), isThaiMark ? pixelHeight : 4);
            widths[ch] = adv;
            cellWidths[ch] = cellW;
            if (xCursor + cellW + cellPad >= atlasW)
            {
                xCursor = cellPad;
                yCursor += maxCellH + cellPad;
            }
            xCursor += cellW + cellPad;
        }

        int atlasH = Math.Max(64, NextPowerOfTwo(yCursor + maxCellH + cellPad));

        var bmi = new GdiNative.BITMAPINFO
        {
            bmiHeader = new GdiNative.BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(GdiNative.BITMAPINFOHEADER),
                biWidth = atlasW,
                biHeight = -atlasH, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            }
        };

        void* bitsPtr = null;
        nint dib = GdiNative.CreateDIBSection(memDc, &bmi, 0, &bitsPtr, 0, 0);
        if (dib == 0 || bitsPtr == null)
        {
            GdiNative.SelectObject(memDc, oldFont);
            GdiNative.DeleteObject(hFont);
            GdiNative.DeleteDC(memDc);
            if (screenDc != 0) _ = GdiNative.ReleaseDC(0, screenDc);
            throw new InvalidOperationException("Failed to allocate GDI DIB section for TrueTypeFont atlas.");
        }
        nint oldBmp = GdiNative.SelectObject(memDc, dib);

        int totalPixels = atlasW * atlasH;
        new Span<uint>(bitsPtr, totalPixels).Clear();

        GdiNative.SetBkMode(memDc, 1); // TRANSPARENT
        GdiNative.SetTextColor(memDc, 0x00FFFFFF); // White

        xCursor = cellPad;
        yCursor = cellPad;
        foreach (char ch in chars)
        {
            int adv = widths[ch];
            int cellW = cellWidths[ch];
            if (xCursor + cellW + cellPad >= atlasW)
            {
                xCursor = cellPad;
                yCursor += maxCellH + cellPad;
            }

            bool isThaiMark = IsThaiCombiningMark(ch);
            int drawX = isThaiMark ? xCursor + cellW / 2 : xCursor;
            int offsetX = isThaiMark ? -(cellW / 2 + pixelHeight / 3) : 0;

            char chVal = ch;
            GdiNative.TextOutW(memDc, drawX, yCursor, &chVal, 1);

            glyphs[ch] = new FontGlyph(new Rectangle(xCursor, yCursor, cellW, maxCellH), adv, offsetX);
            xCursor += cellW + cellPad;
        }

        // Convert GDI BGR0 -> premultiplied RGBA white (lum, lum, lum, lum) so MonoGame BlendState.AlphaBlend tints cleanly without white boxes
        var rgba = new Color[totalPixels];
        byte* src = (byte*)bitsPtr;
        for (int i = 0; i < totalPixels; i++)
        {
            byte b = src[i * 4 + 0];
            byte g = src[i * 4 + 1];
            byte r = src[i * 4 + 2];
            byte lum = (byte)((r + g + b) / 3);
            rgba[i] = new Color(lum, lum, lum, lum);
        }

        var texture = new Texture2D(device, atlasW, atlasH);
        texture.SetData(rgba);

        GdiNative.SelectObject(memDc, oldBmp);
        GdiNative.DeleteObject(dib);
        GdiNative.SelectObject(memDc, oldFont);
        GdiNative.DeleteObject(hFont);
        GdiNative.DeleteDC(memDc);
        _ = GdiNative.ReleaseDC(0, screenDc);

        return new TrueTypeFont(texture, pixelHeight, maxCellH, glyphs, fullPath);
    }

    private static bool IsThaiCombiningMark(char ch) =>
        ch is '\u0E31' or (>= '\u0E34' and <= '\u0E3A') or (>= '\u0E47' and <= '\u0E4E');

    private static string InferFaceName(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (name.Contains("NotoSansJP", StringComparison.OrdinalIgnoreCase)) return "Noto Sans JP";
        if (name.Contains("NotoSans", StringComparison.OrdinalIgnoreCase)) return "Noto Sans";
        if (name.Contains("Inter", StringComparison.OrdinalIgnoreCase)) return "Inter";
        if (name.Contains("Roboto", StringComparison.OrdinalIgnoreCase)) return "Roboto";
        return name;
    }

    private static int NextPowerOfTwo(int v)
    {
        int p = 1;
        while (p < v) p <<= 1;
        return p;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _atlas.Dispose();
        if (!string.IsNullOrWhiteSpace(_fontPath) && OperatingSystem.IsWindows())
            GdiNative.RemoveFontResourceExW(_fontPath, 0x10, 0);
    }

    private static unsafe class GdiNative
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int cx; public int cy; }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern int AddFontResourceExW(string name, uint fl, nint res);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern int RemoveFontResourceExW(string name, uint fl, nint res);

        [DllImport("user32.dll")]
        public static extern nint GetDC(nint hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(nint hWnd, nint hDC);

        [DllImport("gdi32.dll")]
        public static extern nint CreateCompatibleDC(nint hdc);

        [DllImport("gdi32.dll")]
        public static extern int DeleteDC(nint hdc);

        [DllImport("gdi32.dll")]
        public static extern nint SelectObject(nint hdc, nint h);

        [DllImport("gdi32.dll")]
        public static extern int DeleteObject(nint ho);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern nint CreateFontW(int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight, uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);

        [DllImport("gdi32.dll")]
        public static extern int SetBkMode(nint hdc, int mode);

        [DllImport("gdi32.dll")]
        public static extern uint SetTextColor(nint hdc, uint color);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetTextExtentPoint32W(nint hdc, char* lpString, int c, SIZE* psizl);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern int TextOutW(nint hdc, int x, int y, char* lpString, int c);

        [DllImport("gdi32.dll")]
        public static extern nint CreateDIBSection(nint hdc, BITMAPINFO* pbmi, uint usage, void** ppvBits, nint hSection, uint offset);
    }
}
