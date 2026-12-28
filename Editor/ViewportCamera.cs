using ImGuiNET;
using Virgo.Runtime;
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

namespace Virgo.Editor;

internal sealed class ViewportCamera
{
    private float _yaw = 0.72f;
    private float _pitch = 0.58f;
    private float _distance = 12f;
    private Vector3 _target;
    private int _activeAxis = -1;
    private Vector2 _lastMouse;

    public void Draw(SceneDocument scene, int selected, Vector2 origin, Vector2 size)
    {
        if (size.X < 80 || size.Y < 80) return;
        var draw = ImGui.GetWindowDrawList();
        var center = origin + size * 0.5f;
        var scale = MathF.Min(size.X, size.Y) * 0.42f / MathF.Max(2f, _distance);

        var shiftPan = ImGui.GetIO().KeyShift && ImGui.IsMouseDragging(ImGuiMouseButton.Right);
        if (ImGui.IsWindowHovered() && ImGui.IsMouseDragging(ImGuiMouseButton.Right) && !shiftPan)
        {
            var delta = ImGui.GetMouseDragDelta(ImGuiMouseButton.Right);
            _yaw += delta.X * 0.006f;
            _pitch = Math.Clamp(_pitch + delta.Y * 0.006f, -1.35f, 1.35f);
            ImGui.ResetMouseDragDelta(ImGuiMouseButton.Right);
        }
        if (ImGui.IsWindowHovered() && (ImGui.IsMouseDragging(ImGuiMouseButton.Middle) || shiftPan))
        {
            var button = shiftPan ? ImGuiMouseButton.Right : ImGuiMouseButton.Middle;
            var delta = ImGui.GetMouseDragDelta(button);
            var panScale = MathF.Max(0.004f, _distance * 0.0025f);
            _target.X -= delta.X * panScale;
            _target.Z += delta.Y * panScale;
            ImGui.ResetMouseDragDelta(button);
        }
        if (ImGui.IsWindowHovered()) _distance = Math.Clamp(_distance - ImGui.GetIO().MouseWheel * 0.8f, 2f, 80f);

        Vector2 Project(Vector3 p)
        {
            var relative = p - _target;
            var cy = MathF.Cos(_yaw); var sy = MathF.Sin(_yaw);
            var cp = MathF.Cos(_pitch); var sp = MathF.Sin(_pitch);
            var right = relative.X * cy - relative.Z * sy;
            var depth = relative.X * sy + relative.Z * cy;
            var up = relative.Y * cp - depth * sp;
            return center + new Vector2(right, -up) * scale;
        }

        var gridColor = 0xFF303640;
        for (var i = -10; i <= 10; i++)
        {
            draw.AddLine(Project(new Vector3(i, 0, -10)), Project(new Vector3(i, 0, 10)), gridColor);
            draw.AddLine(Project(new Vector3(-10, 0, i)), Project(new Vector3(10, 0, i)), gridColor);
        }
        draw.AddLine(Project(Vector3.Zero), Project(new Vector3(3, 0, 0)), 0xFF4545E8, 2f);
        draw.AddLine(Project(Vector3.Zero), Project(new Vector3(0, 3, 0)), 0xFF54D36A, 2f);
        draw.AddLine(Project(Vector3.Zero), Project(new Vector3(0, 0, 3)), 0xFFE86A48, 2f);
        draw.AddText(Project(new Vector3(3.2f, 0, 0)), 0xFFFF6262, "X");
        draw.AddText(Project(new Vector3(0, 3.2f, 0)), 0xFF62FF78, "Y");
        draw.AddText(Project(new Vector3(0, 0, 3.2f)), 0xFF6D9CFF, "Z");

        for (var i = 0; i < scene.Objects.Count; i++)
        {
            var entity = scene.Objects[i];
            var point = Project(new Vector3(entity.X, entity.Y, entity.Z));
            var halfSize = Math.Clamp(scale * 0.28f, 5f, 13f);
            var color = i == selected ? 0xFF66B8FF : 0xFFD8A35C;
            draw.AddRectFilled(point - new Vector2(halfSize), point + new Vector2(halfSize), color, 2f);
            draw.AddRect(point - new Vector2(halfSize), point + new Vector2(halfSize), 0xFF11151C, 2f);
            draw.AddText(point + new Vector2(halfSize + 4, -8), 0xFFE0E4EA, entity.Name);
        }

        if (selected < 0 || selected >= scene.Objects.Count) return;
        var item = scene.Objects[selected];
        var position = new Vector3(item.X, item.Y, item.Z);
        var pivot = Project(position);
        var axes = new[] { new Vector3(1,0,0), new Vector3(0,1,0), new Vector3(0,0,1) };
        var colors = new[] { 0xFF4545FF, 0xFF62E878, 0xFFFF7C50 };
        var mouse = ImGui.GetMousePos();
        for (var axis = 0; axis < 3; axis++)
        {
            var endpoint = Project(position + axes[axis] * 1.8f);
            draw.AddLine(pivot, endpoint, colors[axis], 3f);
            draw.AddCircleFilled(endpoint, 6f, colors[axis]);
            var hovered = Vector2.DistanceSquared(mouse, endpoint) < 12f * 12f && ImGui.IsWindowHovered();
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left)) { _activeAxis = axis; _lastMouse = mouse; }
            if (ImGui.IsMouseReleased(ImGuiMouseButton.Left)) _activeAxis = -1;
            var axisDir = endpoint - pivot;
            var axisLenSq = axisDir.LengthSquared();
            if (_activeAxis == axis && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                var delta = mouse - _lastMouse;
                _lastMouse = mouse;
                var amount = axisLenSq > 1e-4f
                    ? (Vector2.Dot(delta, axisDir) / axisLenSq) * 1.8f
                    : 0f;
                if (axis == 0) item.X += amount;
                else if (axis == 1) item.Y += amount;
                else item.Z += amount;
            }
        }
    }
}
