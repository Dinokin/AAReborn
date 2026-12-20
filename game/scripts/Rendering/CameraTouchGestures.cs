using Godot;

namespace AAReborn.Rendering;

internal readonly record struct CameraTouchUpdate(Vector2 Orbit, Vector2 Pan, float Scale)
{
    private const float OrbitRadiansPerUnit = .005f;

    internal Vector2 Rotation => Orbit * OrbitRadiansPerUnit;

    internal Vector3 PanOffset(Camera3D camera, float distance, float height)
    {
        float unitsPerPixel = 2 * distance * Mathf.Tan(Mathf.DegToRad(camera.Fov) * .5f) / height;

        return camera.Transform.Basis * new Vector3(-Pan.X, Pan.Y, 0) * unitsPerPixel;
    }
}

internal sealed class CameraTouchGestures
{
    private readonly Dictionary<int, Vector2> _positions = [];

    internal bool Active => _positions.Count != 0;

    internal CameraTouchUpdate? Handle(InputEvent input)
    {
        if (input is InputEventScreenTouch touch)
        {
            Touch(touch.Index, touch.Position, touch.Pressed && !touch.Canceled);

            return new CameraTouchUpdate(Vector2.Zero, Vector2.Zero, 1f);
        }

        return input is InputEventScreenDrag drag ? Drag(drag.Index, drag.Position) : null;
    }

    internal void Touch(int index, Vector2 position, bool pressed)
    {
        if (pressed)
            _positions[index] = position;
        else
            _positions.Remove(index);
    }

    internal CameraTouchUpdate? Drag(int index, Vector2 position)
    {
        if (!_positions.TryGetValue(index, out Vector2 previous))
            return null;

        _positions[index] = position;
        Vector2 delta = position - previous;

        switch (_positions.Count)
        {
            case 1:
                return new CameraTouchUpdate(delta, Vector2.Zero, 1f);
            case 2:
                Vector2 other = _positions.First(finger => finger.Key != index).Value;
                float previousDistance = previous.DistanceTo(other);
                float distance = position.DistanceTo(other);
                float scale = Mathf.IsZeroApprox(previousDistance) || Mathf.IsZeroApprox(distance) ? 1f : distance / previousDistance;

                return new CameraTouchUpdate(Vector2.Zero, delta * 0.5f, scale);
            default:
                return null;
        }
    }

    internal void Reset()
    {
        _positions.Clear();
    }
}