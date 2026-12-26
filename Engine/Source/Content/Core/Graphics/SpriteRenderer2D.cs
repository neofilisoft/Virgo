using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Virgo.Core.Graphics;

/// <summary>Immediate 2D sprite and primitive batcher backed by MonoGame SpriteBatch and a 1x1 white pixel texture.</summary>
public sealed class SpriteRenderer2D : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly SpriteBatch _batch;
    private readonly Texture2D _pixel;
    private bool _begun;
    private bool _disposed;

    public SpriteRenderer2D(GraphicsDevice device)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _batch = new SpriteBatch(device);
        _pixel = new Texture2D(device, 1, 1);
        _pixel.SetData([Color.White]);
    }

    public void Begin(
        Camera2D? camera = null,
        SpriteSortMode sortMode = SpriteSortMode.Deferred,
        BlendState? blendState = null,
        SamplerState? samplerState = null)
    {
        ThrowIfDisposed();
        if (_begun) throw new InvalidOperationException("SpriteRenderer2D.Begin was already called before End.");
        var transform = camera is not null ? camera.GetViewMatrix(_device.Viewport) : Matrix.Identity;
        _batch.Begin(
            sortMode,
            blendState ?? BlendState.AlphaBlend,
            samplerState ?? SamplerState.PointClamp,
            DepthStencilState.None,
            RasterizerState.CullNone,
            effect: null,
            transformMatrix: transform);
        _begun = true;
    }

    public void DrawSprite(
        Texture2D texture,
        Vector2 position,
        Rectangle? sourceRectangle = null,
        Color? tint = null,
        float rotation = 0f,
        Vector2? origin = null,
        Vector2? scale = null,
        SpriteEffects effects = SpriteEffects.None,
        float layerDepth = 0f)
    {
        EnsureBegun();
        ArgumentNullException.ThrowIfNull(texture);
        _batch.Draw(
            texture,
            position,
            sourceRectangle,
            tint ?? Color.White,
            rotation,
            origin ?? Vector2.Zero,
            scale ?? Vector2.One,
            effects,
            layerDepth);
    }

    public void DrawFilledRect(Rectangle destination, Color color, float layerDepth = 0f)
    {
        EnsureBegun();
        _batch.Draw(_pixel, destination, null, color, 0f, Vector2.Zero, SpriteEffects.None, layerDepth);
    }

    public void DrawFilledRect(Vector2 position, Vector2 size, Color color, float layerDepth = 0f)
    {
        EnsureBegun();
        _batch.Draw(_pixel, position, null, color, 0f, Vector2.Zero, size, SpriteEffects.None, layerDepth);
    }

    public void DrawRectOutline(Rectangle rect, Color color, int thickness = 1, float layerDepth = 0f)
    {
        EnsureBegun();
        if (thickness <= 0) return;
        DrawFilledRect(new Rectangle(rect.X, rect.Y, rect.Width, thickness), color, layerDepth);
        DrawFilledRect(new Rectangle(rect.X, rect.Bottom - thickness, rect.Width, thickness), color, layerDepth);
        DrawFilledRect(new Rectangle(rect.X, rect.Y, thickness, rect.Height), color, layerDepth);
        DrawFilledRect(new Rectangle(rect.Right - thickness, rect.Y, thickness, rect.Height), color, layerDepth);
    }

    public void DrawString(SpriteFont font, string text, Vector2 position, Color color, float scale = 1f, float layerDepth = 0f)
    {
        EnsureBegun();
        ArgumentNullException.ThrowIfNull(font);
        _batch.DrawString(font, text, position, color, 0f, Vector2.Zero, scale, SpriteEffects.None, layerDepth);
    }

    public void DrawText(TrueTypeFont font, string text, Vector2 position, Color color, float scale = 1f, float layerDepth = 0f)
    {
        EnsureBegun();
        ArgumentNullException.ThrowIfNull(font);
        if (string.IsNullOrEmpty(text)) return;

        float x = position.X;
        float y = position.Y;
        foreach (char ch in text)
        {
            if (ch == '\n')
            {
                x = position.X;
                y += font.LineHeight * scale;
                continue;
            }
            if (ch == '\r') continue;
            if (font.TryGetGlyph(ch, out var glyph))
            {
                _batch.Draw(font.Atlas, new Vector2(x + glyph.OffsetX * scale, y), glyph.SourceRect, color, 0f, Vector2.Zero, scale, SpriteEffects.None, layerDepth);
                x += glyph.AdvanceX * scale;
            }
        }
    }

    public void End()
    {
        ThrowIfDisposed();
        if (!_begun) throw new InvalidOperationException("SpriteRenderer2D.End was called without a matching Begin.");
        _batch.End();
        _begun = false;
    }

    private void EnsureBegun()
    {
        ThrowIfDisposed();
        if (!_begun) throw new InvalidOperationException("Call SpriteRenderer2D.Begin before issuing draw commands.");
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(SpriteRenderer2D));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pixel.Dispose();
        _batch.Dispose();
    }
}
