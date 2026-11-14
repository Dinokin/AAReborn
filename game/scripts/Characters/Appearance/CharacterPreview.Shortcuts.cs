using Godot;

public partial class CharacterPreview
{
    private float _roll;
    private GameCameraPose? _conversationResetCamera;

    internal bool HandleViewShortcut(InputEventKey key)
    {
        return HandleRenderingShortcut(key) || HandleCameraShortcut(key);
    }

    internal bool HandleRenderingShortcut(InputEventKey key)
    {
        if (!CameraShortcutsAvailable(key) || key.Echo)
        {
            return false;
        }

        Key code = GameCameraShortcuts.Code(key);
        switch (code)
        {
            case Key.Key1:
            case Key.Key2:
            case Key.Key3:
                return GameSettings.Instance.ToggleDisplayShortcut(code);
            default:
                return false;
        }
    }

    private bool CameraShortcutsAvailable(InputEventKey key)
    {
        return key.Pressed && !key.CtrlPressed && !key.AltPressed && !key.MetaPressed &&
            PreviewAvailable && !_cardRender && IsVisibleInTree() && CanProcess() &&
            GetGlobalRect().Intersects(GetViewport().GetVisibleRect()) &&
            GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit);
    }

    internal bool HandleCameraShortcut(InputEventKey key)
    {
        if (!CameraShortcutsAvailable(key))
        {
            return false;
        }

        Key code = GameCameraShortcuts.Code(key);
        CameraShortcut command = GameCameraShortcuts.Command(code);
        if (command == CameraShortcut.None)
        {
            return false;
        }

        var angles = new Vector3(_pitch, _yaw, _roll);
        var current = new GameCameraPose(
            angles,
            _focus,
            _distance,
            _camera.Fov);
        float focusHeight = _conversation ? ConversationFocusHeight : DefaultFocusHeight;
        var target = new Vector3(0, focusHeight, 0);
        float distance = _conversation ? ConversationCameraDistance : DefaultCameraDistance;
        float fov = Mathf.RadToDeg(NativeVerticalFov);
        var defaultPose = new GameCameraPose(
            Vector3.Zero,
            target,
            distance,
            fov);
        var reset = _conversationResetCamera ?? defaultPose;
        var pose = GameCameraShortcuts.Apply(current, reset, command);
        ApplyShortcutCamera(pose);

        return true;
    }

    private void ApplyShortcutCamera(GameCameraPose pose)
    {
        _pitch = pose.Angles.X;
        _yaw = pose.Angles.Y;
        _roll = pose.Angles.Z;
        _focus = pose.Target;
        _distance = pose.Dolly;
        _camera.Fov = pose.Fov;
        UpdateCamera();
    }
}
