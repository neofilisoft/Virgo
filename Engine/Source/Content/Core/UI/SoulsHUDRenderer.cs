using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Virgo.Core.UI;

/// <summary>Draws a Souls-style HUD with game-provided font, pixel, emblem and icon atlas resources.</summary>
public sealed class SoulsHUDRenderer : IDisposable
{
    private const float CrossfadeDuration = 0.16f;
    private readonly SpriteBatch _batch;
    private readonly SpriteFont _font;
    private readonly Texture2D _pixel;
    private readonly Texture2D? _emblem;
    private readonly Texture2D? _iconAtlas;
    private readonly Func<int, Rectangle>? _iconSource;
    private EquipmentLoadout? _attachedLoadout;
    private readonly Dictionary<SlotType, IconFade> _iconFades = new();
    private bool _disposed;

    private sealed class IconFade(ItemData? previous, float remaining)
    {
        public ItemData? Previous { get; } = previous;
        public float Remaining { get; set; } = remaining;
    }

    public SoulsHUDRenderer(SpriteBatch batch, SpriteFont font, Texture2D pixel,
        Texture2D? iconAtlas = null, Func<int, Rectangle>? iconSource = null, Texture2D? emblem = null)
    {
        _batch = batch ?? throw new ArgumentNullException(nameof(batch));
        _font = font ?? throw new ArgumentNullException(nameof(font));
        _pixel = pixel ?? throw new ArgumentNullException(nameof(pixel));
        if (iconSource is not null && iconAtlas is null) throw new ArgumentException("An icon atlas is required when an icon source mapper is supplied.", nameof(iconAtlas));
        _iconAtlas = iconAtlas;
        _iconSource = iconSource;
        _emblem = emblem;
    }

    public void Draw(HUDState state, HUDLayout layout)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(layout);
        Attach(state);
        if (_emblem is not null) _batch.Draw(_emblem, FitInside(_emblem, layout.GetEmblemRect()), Color.White);

        DrawStatBar(layout, 0, state.Hp, new Color(150, 35, 30));
        DrawStatBar(layout, 1, state.Mp, new Color(45, 75, 160));
        DrawStatBar(layout, 2, state.Stamina, new Color(55, 125, 55));

        foreach (var slot in Enum.GetValues<SlotType>()) DrawSlot(state, layout, slot);

        DrawCurrentItemLabel(state, layout, SlotType.Spell, layout.GetSpellLabelRect(), showStack: false);
        DrawCurrentItemLabel(state, layout, SlotType.Consumable, layout.GetConsumableLabelRect(), showStack: true);
        DrawTextRight(state.Souls.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), layout.GetSoulsRect(), Color.White, layout.UiScale);

        if (!string.IsNullOrWhiteSpace(state.InteractionPrompt))
        {
            var rect = layout.GetPromptRect();
            DrawRect(rect, new Color(0, 0, 0, 190));
            DrawTextCentered(state.InteractionPrompt, rect, Color.White, layout.UiScale);
        }
    }

    /// <summary>Subscribes to the active loadout so item icon changes can crossfade.</summary>
    public void Attach(HUDState state)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(state);
        if (ReferenceEquals(_attachedLoadout, state.Loadout)) return;
        Detach();
        _attachedLoadout = state.Loadout;
        _attachedLoadout.CurrentChanged += OnCurrentChanged;
    }

    public void Detach()
    {
        if (_attachedLoadout is not null) _attachedLoadout.CurrentChanged -= OnCurrentChanged;
        _attachedLoadout = null;
        _iconFades.Clear();
    }

    public void Update(float deltaTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!float.IsFinite(deltaTime) || deltaTime < 0) throw new ArgumentOutOfRangeException(nameof(deltaTime));
        foreach (var slot in _iconFades.Keys.ToArray())
        {
            var fade = _iconFades[slot];
            fade.Remaining -= deltaTime;
            if (fade.Remaining <= 0) _iconFades.Remove(slot);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Detach();
        _disposed = true;
    }

    private void OnCurrentChanged(SlotType slot, ItemData? oldItem, ItemData? newItem)
    {
        if (oldItem?.IconIndex == newItem?.IconIndex) return;
        _iconFades[slot] = new IconFade(oldItem, CrossfadeDuration);
    }

    private void DrawStatBar(HUDLayout layout, int index, StatBar bar, Color fill)
    {
        var rect = layout.GetStatusBarRect(index, bar.GetBarWidth() * layout.UiScale);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        DrawRect(new HUDRect(rect.X - 2 * layout.UiScale, rect.Y - 2 * layout.UiScale, rect.Width + 4 * layout.UiScale, rect.Height + 4 * layout.UiScale), new Color(0, 0, 0, 185));
        var delayedWidth = rect.Width * bar.GetDelayedRatio();
        var fillWidth = rect.Width * bar.GetFillRatio();
        DrawBarLayer(rect, 0, delayedWidth, new Color(180, 135, 45));
        DrawBarLayer(rect, 0, fillWidth, fill);
        foreach (var layer in bar.OverlayLayers)
        {
            var start = rect.X + rect.Width * layer.StartRatio;
            var width = rect.Width * (layer.EndRatio - layer.StartRatio);
            DrawBarLayer(rect, start - rect.X, width, layer.Color);
        }
        DrawRect(new HUDRect(rect.X, rect.Y, rect.Width, Math.Max(1, layout.UiScale)), new Color(220, 215, 190, 145));
    }

    private void DrawBarLayer(HUDRect barRect, float horizontalOffset, float width, Color color)
    {
        if (width <= 0) return;
        DrawRect(new HUDRect(barRect.X + horizontalOffset, barRect.Y, width, barRect.Height), color);
    }

    private void DrawSlot(HUDState state, HUDLayout layout, SlotType slot)
    {
        var rect = layout.GetSlotRect(slot);
        DrawRect(rect, new Color(12, 12, 14, 190));
        var border = state.Loadout.GetCurrent(slot) is null ? new Color(145, 135, 110, 170) : new Color(205, 180, 120, 235);
        DrawBorder(rect, border, Math.Max(1, layout.UiScale));
        var item = state.Loadout.GetCurrent(slot);
        if (item is null) return;
        if (_iconAtlas is not null && _iconSource is not null)
        {
            if (_iconFades.TryGetValue(slot, out var fade) && fade.Previous is { } previous && previous.IconIndex != item.IconIndex)
            {
                var progress = 1f - Math.Clamp(fade.Remaining / CrossfadeDuration, 0, 1);
                DrawIcon(previous, rect, layout.UiScale, 1f - progress);
                DrawIcon(item, rect, layout.UiScale, progress);
            }
            else DrawIcon(item, rect, layout.UiScale, item.CurrentStack <= 0 ? 0.32f : 1f);
            if (item.CurrentStack <= 0)
            {
                var inset = 5 * layout.UiScale;
                DrawRect(new HUDRect(rect.X + inset, rect.Y + inset, rect.Width - inset * 2, rect.Height - inset * 2), new Color(10, 10, 12, 115));
            }
        }
        if (slot == SlotType.Consumable && (item.MaxStack > 1 || item.CurrentStack <= 0))
        {
            var stack = item.CurrentStack.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var size = _font.MeasureString(stack) * layout.UiScale;
            var position = new Vector2(rect.X + rect.Width - size.X - 3 * layout.UiScale, rect.Y + rect.Height - size.Y - 1 * layout.UiScale);
            _batch.DrawString(_font, stack, position, Color.White, 0, Vector2.Zero, layout.UiScale, SpriteEffects.None, 0);
        }
    }

    private void DrawIcon(ItemData item, HUDRect slotRect, float scale, float opacity)
    {
        if (_iconAtlas is null || _iconSource is null || opacity <= 0) return;
        var source = _iconSource(item.IconIndex);
        ValidateSource(source, _iconAtlas);
        var inset = 5 * scale;
        _batch.Draw(_iconAtlas, ToRectangle(new HUDRect(slotRect.X + inset, slotRect.Y + inset, slotRect.Width - inset * 2, slotRect.Height - inset * 2)), source, Color.White * opacity);
    }

    private void DrawCurrentItemLabel(HUDState state, HUDLayout layout, SlotType slot, HUDRect rect, bool showStack)
    {
        var item = state.Loadout.GetCurrent(slot);
        if (item is null) return;
        var text = showStack && item.MaxStack > 1 ? $"{item.DisplayName}  {item.CurrentStack}" : item.DisplayName;
        _batch.DrawString(_font, text, new Vector2(rect.X, rect.Y), Color.White, 0, Vector2.Zero, layout.UiScale, SpriteEffects.None, 0);
    }

    private void DrawTextRight(string text, HUDRect rect, Color color, float scale)
    {
        var size = _font.MeasureString(text) * scale;
        _batch.DrawString(_font, text, new Vector2(rect.X + rect.Width - size.X, rect.Y), color, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
    }

    private void DrawTextCentered(string text, HUDRect rect, Color color, float scale)
    {
        var size = _font.MeasureString(text) * scale;
        _batch.DrawString(_font, text, new Vector2(rect.X + (rect.Width - size.X) * 0.5f, rect.Y + (rect.Height - size.Y) * 0.5f), color, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
    }

    private void DrawBorder(HUDRect rect, Color color, float thickness)
    {
        DrawRect(new HUDRect(rect.X, rect.Y, rect.Width, thickness), color);
        DrawRect(new HUDRect(rect.X, rect.Y + rect.Height - thickness, rect.Width, thickness), color);
        DrawRect(new HUDRect(rect.X, rect.Y, thickness, rect.Height), color);
        DrawRect(new HUDRect(rect.X + rect.Width - thickness, rect.Y, thickness, rect.Height), color);
    }

    private void DrawRect(HUDRect rect, Color color)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        _batch.Draw(_pixel, ToRectangle(rect), color);
    }

    private static Rectangle ToRectangle(HUDRect rect) => new((int)MathF.Round(rect.X), (int)MathF.Round(rect.Y), Math.Max(1, (int)MathF.Round(rect.Width)), Math.Max(1, (int)MathF.Round(rect.Height)));
    private static Rectangle FitInside(Texture2D texture, HUDRect bounds)
    {
        var factor = Math.Min(bounds.Width / texture.Width, bounds.Height / texture.Height);
        var width = texture.Width * factor;
        var height = texture.Height * factor;
        return ToRectangle(new HUDRect(bounds.X + (bounds.Width - width) * 0.5f, bounds.Y + (bounds.Height - height) * 0.5f, width, height));
    }
    private static void ValidateSource(Rectangle source, Texture2D atlas)
    {
        if (source.Width <= 0 || source.Height <= 0 || source.X < 0 || source.Y < 0 || source.Right > atlas.Width || source.Bottom > atlas.Height)
            throw new InvalidDataException("HUD icon source rectangle is outside the supplied atlas.");
    }
}
