using Microsoft.Xna.Framework.Input;

namespace Virgo.Core.Input;

public sealed class InputManager
{
    private KeyboardState _previous;
    private MouseState _previousMouse;
    public KeyboardState Current { get; private set; }
    public MouseState CurrentMouse { get; private set; }
    public void Update() { _previous = Current; _previousMouse = CurrentMouse; Current = Keyboard.GetState(); CurrentMouse = Mouse.GetState(); }
    public void Reset() { Current = Keyboard.GetState(); _previous = Current; CurrentMouse = Mouse.GetState(); _previousMouse = CurrentMouse; }
    public bool Pressed(Keys key) => Current.IsKeyDown(key) && !_previous.IsKeyDown(key);
    public bool Down(Keys key) => Current.IsKeyDown(key);
    public bool Released(Keys key) => !Current.IsKeyDown(key) && _previous.IsKeyDown(key);
    public bool MousePressed(MouseButton button) => MouseDown(CurrentMouse, button) && !MouseDown(_previousMouse, button);
    public bool MouseDown(MouseButton button) => MouseDown(CurrentMouse, button);
    public bool MouseReleased(MouseButton button) => !MouseDown(CurrentMouse, button) && MouseDown(_previousMouse, button);

    private static bool MouseDown(MouseState state, MouseButton button) => button switch
    {
        MouseButton.Left => state.LeftButton == ButtonState.Pressed,
        MouseButton.Right => state.RightButton == ButtonState.Pressed,
        MouseButton.Middle => state.MiddleButton == ButtonState.Pressed,
        MouseButton.XButton1 => state.XButton1 == ButtonState.Pressed,
        MouseButton.XButton2 => state.XButton2 == ButtonState.Pressed,
        _ => false
    };
}

public enum MouseButton { Left, Right, Middle, XButton1, XButton2 }
