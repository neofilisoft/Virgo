using Microsoft.Xna.Framework.Input;

namespace Virgo.Core.Input;

public enum GameAction
{
    Attack, Parry, CastSkill, Inventory, Map, Menu, Interact, CharacterStatus,
    MoveForward, MoveLeft, MoveBackward, MoveRight, QuickItem, Sprint, Crouch,
    Jump, Dodge, Backstep, OffHand,
    CycleSpell, CycleLeftHand, CycleRightHand, CycleConsumable
}

public enum ActivationMode { Hold, Toggle }
public enum InputBindingKind { Keyboard, Mouse }
public readonly record struct InputBinding(InputBindingKind Kind, Keys Key, MouseButton MouseButton)
{
    public static InputBinding Keyboard(Keys key) => new(InputBindingKind.Keyboard, key, default);
    public static InputBinding Mouse(MouseButton button) => new(InputBindingKind.Mouse, default, button);
}

/// <summary>Rebindable game controls, separate from platform polling.</summary>
public sealed class InputMapping
{
    private readonly InputManager _input;
    private readonly Dictionary<GameAction, InputBinding> _bindings = new();
    private readonly HashSet<GameAction> _toggles = [];
    private readonly HashSet<GameAction> _previousRaw = [];

    public ActivationMode SprintMode { get; set; } = ActivationMode.Hold;
    public bool SprintToggle => _toggles.Contains(GameAction.Sprint);
    public bool Crouched => _toggles.Contains(GameAction.Crouch);
    public float MoveX => (IsHeld(GameAction.MoveRight) ? 1 : 0) - (IsHeld(GameAction.MoveLeft) ? 1 : 0);
    public float MoveY => (IsHeld(GameAction.MoveForward) ? 1 : 0) - (IsHeld(GameAction.MoveBackward) ? 1 : 0);

    public InputMapping(InputManager input, bool useSoulsPcDefaults = true)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        if (useSoulsPcDefaults) SetSoulsPcDefaults();
    }

    public IReadOnlyDictionary<GameAction, InputBinding> Bindings => _bindings;
    public bool HasBinding(GameAction action) => _bindings.ContainsKey(action);
    public void Bind(GameAction action, InputBinding binding)
    {
        if (!Enum.IsDefined(action)) throw new ArgumentOutOfRangeException(nameof(action));
        if (binding.Kind == InputBindingKind.Keyboard && !Enum.IsDefined(binding.Key)) throw new ArgumentOutOfRangeException(nameof(binding));
        if (binding.Kind == InputBindingKind.Mouse && !Enum.IsDefined(binding.MouseButton)) throw new ArgumentOutOfRangeException(nameof(binding));
        _bindings[action] = binding;
        _toggles.Remove(action);
        _previousRaw.Remove(action);
    }

    public bool RemoveBinding(GameAction action)
    {
        _toggles.Remove(action); _previousRaw.Remove(action);
        return _bindings.Remove(action);
    }

    public bool IsPressed(GameAction action)
    {
        var binding = GetBinding(action);
        return binding.Kind == InputBindingKind.Keyboard ? _input.Pressed(binding.Key) : _input.MousePressed(binding.MouseButton);
    }

    public bool IsReleased(GameAction action)
    {
        var binding = GetBinding(action);
        return binding.Kind == InputBindingKind.Keyboard ? _input.Released(binding.Key) : _input.MouseReleased(binding.MouseButton);
    }

    public bool IsHeld(GameAction action)
    {
        if (action == GameAction.Sprint && SprintMode == ActivationMode.Toggle || action == GameAction.Crouch)
            return _toggles.Contains(action);
        var binding = GetBinding(action);
        return binding.Kind == InputBindingKind.Keyboard ? _input.Down(binding.Key) : _input.MouseDown(binding.MouseButton);
    }

    /// <summary>Call once per frame after InputManager.Update to process toggle actions.</summary>
    public void Update()
    {
        ProcessToggle(GameAction.Crouch);
        if (SprintMode == ActivationMode.Toggle) ProcessToggle(GameAction.Sprint);
        else _toggles.Remove(GameAction.Sprint);
    }

    public void SetSprintMode(ActivationMode mode)
    {
        SprintMode = mode;
        if (mode == ActivationMode.Hold) _toggles.Remove(GameAction.Sprint);
        _previousRaw.Remove(GameAction.Sprint);
    }

    private void ProcessToggle(GameAction action)
    {
        if (!_bindings.TryGetValue(action, out var binding)) { _toggles.Remove(action); _previousRaw.Remove(action); return; }
        var down = binding.Kind == InputBindingKind.Keyboard ? _input.Down(binding.Key) : _input.MouseDown(binding.MouseButton);
        if (down && !_previousRaw.Contains(action))
        {
            if (!_toggles.Add(action)) _toggles.Remove(action);
            _previousRaw.Add(action);
        }
        else if (!down) _previousRaw.Remove(action);
    }

    private InputBinding GetBinding(GameAction action) => _bindings.TryGetValue(action, out var binding)
        ? binding : throw new InvalidOperationException($"No input binding exists for {action}.");

    private void SetSoulsPcDefaults()
    {
        Bind(GameAction.Attack, InputBinding.Mouse(MouseButton.Left));
        Bind(GameAction.Parry, InputBinding.Keyboard(Keys.Tab));
        Bind(GameAction.CastSkill, InputBinding.Keyboard(Keys.Q));
        Bind(GameAction.Inventory, InputBinding.Keyboard(Keys.I));
        Bind(GameAction.Map, InputBinding.Keyboard(Keys.M));
        Bind(GameAction.Menu, InputBinding.Keyboard(Keys.Escape));
        Bind(GameAction.Interact, InputBinding.Keyboard(Keys.E));
        Bind(GameAction.CharacterStatus, InputBinding.Keyboard(Keys.P));
        Bind(GameAction.MoveForward, InputBinding.Keyboard(Keys.W));
        Bind(GameAction.MoveLeft, InputBinding.Keyboard(Keys.A));
        Bind(GameAction.MoveBackward, InputBinding.Keyboard(Keys.S));
        Bind(GameAction.MoveRight, InputBinding.Keyboard(Keys.D));
        Bind(GameAction.QuickItem, InputBinding.Keyboard(Keys.R));
        Bind(GameAction.Sprint, InputBinding.Keyboard(Keys.LeftShift));
        Bind(GameAction.Crouch, InputBinding.Keyboard(Keys.C));
        Bind(GameAction.Jump, InputBinding.Keyboard(Keys.Space));
        Bind(GameAction.Dodge, InputBinding.Keyboard(Keys.LeftControl));
        Bind(GameAction.Backstep, InputBinding.Keyboard(Keys.LeftAlt));
        Bind(GameAction.OffHand, InputBinding.Mouse(MouseButton.Right));
        Bind(GameAction.CycleSpell, InputBinding.Keyboard(Keys.Up));
        Bind(GameAction.CycleLeftHand, InputBinding.Keyboard(Keys.Left));
        Bind(GameAction.CycleRightHand, InputBinding.Keyboard(Keys.Right));
        Bind(GameAction.CycleConsumable, InputBinding.Keyboard(Keys.Down));
    }
}
