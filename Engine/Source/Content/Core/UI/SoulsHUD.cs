using Microsoft.Xna.Framework;
using Virgo.Core.Input;

namespace Virgo.Core.UI;

public enum SlotType { Spell, LeftHand, RightHand, Consumable }

public sealed record ItemData(string Id, string DisplayName, int IconIndex, int MaxStack = 1, int CurrentStack = 1, bool RemoveWhenDepleted = true)
{
    public ItemData Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(DisplayName) || IconIndex < 0 || MaxStack < 1 || CurrentStack < 0 || CurrentStack > MaxStack)
            throw new ArgumentException("Item identity, icon and stack values are invalid.");
        return this;
    }
}

public sealed class StatBar
{
    private float _max = 100;
    private float _current = 100;
    private float _delayed = 100;
    private HUDBarOverlay[] _overlayLayers = [];
    public float Current { get => _current; set => _current = Math.Clamp(FiniteNonNegative(value), 0, Max); }
    public float Max { get => _max; set { _max = FiniteNonNegative(value); _current = Math.Min(_current, _max); _delayed = Math.Clamp(_delayed, _current, _max); } }
    public float Delayed { get => _delayed; set => _delayed = Math.Clamp(FiniteNonNegative(value), Current, Max); }
    public float BaseMax { get; init; } = 100;
    public float BaseWidth { get; init; } = 200;
    public float ExtraWidthPerStat { get; init; } = 0.8f;
    public float GetBarWidth() => BaseWidth + MathF.Max(0, Max - BaseMax) * ExtraWidthPerStat;
    public float GetFillRatio() => Max <= 0 ? 0 : Math.Clamp(Current / Max, 0, 1);
    public float GetDelayedRatio() => Max <= 0 ? 0 : Math.Clamp(Delayed / Max, 0, 1);
    public IReadOnlyList<HUDBarOverlay> OverlayLayers => _overlayLayers;
    public void SetOverlayLayers(IEnumerable<HUDBarOverlay> layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var next = layers.ToArray();
        if (next.Any(layer => !float.IsFinite(layer.StartRatio) || !float.IsFinite(layer.EndRatio) || layer.StartRatio < 0 || layer.EndRatio > 1 || layer.EndRatio <= layer.StartRatio))
            throw new ArgumentOutOfRangeException(nameof(layers), "Bar overlay ranges must be finite, ordered, and within 0..1.");
        _overlayLayers = next;
    }
    public void SetCurrent(float value, bool preserveDamageTrail = true)
    {
        var next = Math.Clamp(FiniteNonNegative(value), 0, Max);
        if (preserveDamageTrail && next < Current) Delayed = Math.Max(Delayed, Current);
        Current = next;
        if (!preserveDamageTrail || next > Delayed) Delayed = next;
    }
    public void TickDamageDelay(float deltaTime, float drainSpeed = 60)
    {
        if (!float.IsFinite(deltaTime) || deltaTime < 0 || !float.IsFinite(drainSpeed) || drainSpeed < 0) throw new ArgumentOutOfRangeException(nameof(deltaTime));
        if (Delayed > Current) Delayed = Math.Max(Current, Delayed - drainSpeed * deltaTime);
    }
    private static float FiniteNonNegative(float value) => float.IsFinite(value) && value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
}

/// <summary>A colored segment drawn over a stat bar, expressed as normalized start and end positions.</summary>
public readonly record struct HUDBarOverlay(float StartRatio, float EndRatio, Color Color);

public sealed class EquipmentLoadout
{
    private readonly Dictionary<SlotType, List<ItemData>> _slots = Enum.GetValues<SlotType>().ToDictionary(slot => slot, _ => new List<ItemData>());
    private readonly Dictionary<SlotType, int> _indices = Enum.GetValues<SlotType>().ToDictionary(slot => slot, _ => -1);
    public event Action<SlotType, ItemData?, ItemData?>? CurrentChanged;
    public IReadOnlyList<ItemData> GetItems(SlotType type) => _slots[type].AsReadOnly();
    public int GetIndex(SlotType type) => _indices[type];
    public ItemData? GetCurrent(SlotType type)
    {
        var list = _slots[type]; var index = _indices[type];
        return index >= 0 && index < list.Count ? list[index] : null;
    }
    public void SetSlotItems(SlotType type, IEnumerable<ItemData> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var oldItem = GetCurrent(type);
        var list = items.Select(item => item.Validate()).ToList();
        _slots[type] = list; _indices[type] = list.Count == 0 ? -1 : 0;
        var current = GetCurrent(type);
        if (!Equals(oldItem, current)) CurrentChanged?.Invoke(type, oldItem, current);
    }
    public bool Cycle(SlotType type, int direction)
    {
        if (direction == 0) return false;
        var list = _slots[type];
        if (list.Count <= 1) return false;
        var oldItem = GetCurrent(type);
        var current = _indices[type];
        if (current < 0)
        {
            _indices[type] = 0;
            CurrentChanged?.Invoke(type, oldItem, GetCurrent(type));
            return true;
        }
        var delta = ((direction % list.Count) + list.Count) % list.Count;
        _indices[type] = (current + delta) % list.Count;
        CurrentChanged?.Invoke(type, oldItem, GetCurrent(type));
        return true;
    }
    public bool ConsumeCurrent(SlotType type)
    {
        var list = _slots[type]; var index = _indices[type];
        if (index < 0 || index >= list.Count || list[index].CurrentStack <= 0) return false;
        var item = list[index];
        if (item.CurrentStack == 1 && item.RemoveWhenDepleted)
        {
            list.RemoveAt(index);
            _indices[type] = list.Count == 0 ? -1 : Math.Min(index, list.Count - 1);
        }
        else list[index] = item with { CurrentStack = item.CurrentStack - 1 };
        CurrentChanged?.Invoke(type, item, GetCurrent(type));
        return true;
    }
}

public sealed class HUDState(StatBar hp, StatBar mp, StatBar stamina, EquipmentLoadout loadout, int souls)
{
    public StatBar Hp { get; } = hp ?? throw new ArgumentNullException(nameof(hp));
    public StatBar Mp { get; } = mp ?? throw new ArgumentNullException(nameof(mp));
    public StatBar Stamina { get; } = stamina ?? throw new ArgumentNullException(nameof(stamina));
    public EquipmentLoadout Loadout { get; } = loadout ?? throw new ArgumentNullException(nameof(loadout));
    public int Souls { get; set; } = Math.Max(0, souls);
    public string? InteractionPrompt { get; set; }
    public void Update(float deltaTime) { Hp.TickDamageDelay(deltaTime); Mp.TickDamageDelay(deltaTime); Stamina.TickDamageDelay(deltaTime); }
}

public readonly record struct HUDRect(float X, float Y, float Width, float Height);

/// <summary>Screen-space layout data. Coordinates scale from a 1920 by 1080 reference canvas.</summary>
public sealed class HUDLayout
{
    private const float ReferenceWidth = 1920;
    private const float ReferenceHeight = 1080;
    public float ScreenWidth { get; set; }
    public float ScreenHeight { get; set; }
    public float UiScale { get; private set; } = 1;
    public HUDLayout(float screenWidth, float screenHeight, float? uiScale = null) => Resize(screenWidth, screenHeight, uiScale);
    public void Resize(float width, float height, float? uiScale = null)
    {
        if (!float.IsFinite(width) || width <= 0 || !float.IsFinite(height) || height <= 0 || uiScale is { } explicitScale && (!float.IsFinite(explicitScale) || explicitScale <= 0)) throw new ArgumentOutOfRangeException(nameof(width));
        ScreenWidth = width;
        ScreenHeight = height;
        UiScale = uiScale ?? Math.Min(width / ReferenceWidth, height / ReferenceHeight);
    }
    public HUDRect GetEmblemRect() => new(24 * UiScale, 20 * UiScale, 64 * UiScale, 64 * UiScale);
    public HUDRect GetStatusBarRect(int index, float width) => index is < 0 or > 2 || !float.IsFinite(width) || width < 0 ? throw new ArgumentOutOfRangeException(nameof(index)) : new(92 * UiScale, (26 + index * 18) * UiScale, width, 10 * UiScale);
    public HUDRect GetSlotRect(SlotType type)
    {
        var size = 56 * UiScale; var cx = 96 * UiScale; var cy = ScreenHeight - 110 * UiScale; var offset = 66 * UiScale;
        return type switch
        {
            SlotType.Spell => new(cx - size / 2, cy - offset - size / 2, size, size),
            SlotType.LeftHand => new(cx - offset - size / 2, cy - size / 2, size, size),
            SlotType.RightHand => new(cx + offset - size / 2, cy - size / 2, size, size),
            SlotType.Consumable => new(cx - size / 2, cy + offset - size / 2, size, size),
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
    }
    public HUDRect GetSpellLabelRect() => new(48 * UiScale, ScreenHeight - 232 * UiScale, 160 * UiScale, 24 * UiScale);
    public HUDRect GetConsumableLabelRect() => new(48 * UiScale, ScreenHeight - 52 * UiScale, 160 * UiScale, 24 * UiScale);
    public HUDRect GetSoulsRect() => new(ScreenWidth - 190 * UiScale, ScreenHeight - 56 * UiScale, 160 * UiScale, 32 * UiScale);
    public HUDRect GetPromptRect() => new(ScreenWidth * 0.25f, ScreenHeight - 96 * UiScale, ScreenWidth * 0.5f, 34 * UiScale);
}

public sealed class HUDController(HUDState state)
{
    public HUDState State { get; } = state ?? throw new ArgumentNullException(nameof(state));
    public bool OnSlotSwitchInput(SlotType type, int direction) => State.Loadout.Cycle(type, direction);
    public bool OnUseConsumable() => State.Loadout.ConsumeCurrent(SlotType.Consumable);
}

/// <summary>Routes configurable input actions to HUD equipment selection and item use.</summary>
public sealed class HUDInputRouter(HUDController controller, InputMapping mapping)
{
    public HUDController Controller { get; } = controller ?? throw new ArgumentNullException(nameof(controller));
    public InputMapping Mapping { get; } = mapping ?? throw new ArgumentNullException(nameof(mapping));
    public void Update()
    {
        Cycle(GameAction.CycleSpell, SlotType.Spell);
        Cycle(GameAction.CycleLeftHand, SlotType.LeftHand);
        Cycle(GameAction.CycleRightHand, SlotType.RightHand);
        Cycle(GameAction.CycleConsumable, SlotType.Consumable);
        if (Mapping.HasBinding(GameAction.QuickItem) && Mapping.IsPressed(GameAction.QuickItem)) Controller.OnUseConsumable();
    }
    private void Cycle(GameAction action, SlotType slot)
    {
        if (!Mapping.HasBinding(action)) return;
        if (Mapping.IsPressed(action)) Controller.OnSlotSwitchInput(slot, 1);
    }
}
