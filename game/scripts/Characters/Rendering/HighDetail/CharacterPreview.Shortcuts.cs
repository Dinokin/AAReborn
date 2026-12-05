using Godot;
using AAReborn.Rendering;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private float _roll;
    private GameCameraPose? _conversationResetCamera;

    internal bool HandleViewShortcut(InputEventKey keyEvent)
    {
        return HandleRenderingShortcut(keyEvent) || HandleCameraShortcut(keyEvent);
    }

    internal bool HandleRenderingShortcut(InputEventKey keyEvent)
    {
        if (!CameraShortcutsAvailable(keyEvent) || keyEvent.Echo)
        {
            return false;
        }

        Key code = GameCameraShortcuts.Code(keyEvent);
        switch (code)
        {
            case Key.Key1:
            case Key.Key2:
            case Key.Key3:
                return DisplayShortcuts.Toggle(code);
            default:
                return false;
        }
    }

    private bool CameraShortcutsAvailable(InputEventKey keyEvent)
    {
        return keyEvent.Pressed && !keyEvent.CtrlPressed && !keyEvent.AltPressed && !keyEvent.MetaPressed &&
            HasVisibleModel && !_cardRender && CanProcess() &&
            GetGlobalRect().Intersects(GetViewport().GetVisibleRect()) &&
            GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit);
    }

    internal bool HandleCameraShortcut(InputEventKey keyEvent)
    {
        if (!CameraShortcutsAvailable(keyEvent))
        {
            return false;
        }

        Key code = GameCameraShortcuts.Code(keyEvent);
        CameraShortcut command = GameCameraShortcuts.Command(code);
        if (command == CameraShortcut.None)
        {
            return false;
        }

        var angles = new Vector3(_pitch, _yaw, _roll);
        var currentCameraPose = new GameCameraPose(
            angles,
            _focus,
            _distance,
            _camera.Fov);
        float focusHeight = _conversation ? ConversationFocusHeight : DefaultFocusHeight;
        var defaultFocus = new Vector3(0, focusHeight, 0);
        float distance = _conversation ? ConversationCameraDistance : DefaultCameraDistance;
        float fov = Mathf.RadToDeg(NativeVerticalFovRadians);
        var defaultPose = new GameCameraPose(
            Vector3.Zero,
            defaultFocus,
            distance,
            fov);
        var reset = _conversationResetCamera ?? defaultPose;
        var pose = GameCameraShortcuts.Apply(currentCameraPose, reset, command);
        ApplyShortcutCamera(pose);

        return true;
    }

    private void ApplyShortcutCamera(GameCameraPose pose)
    {
        _pitch = pose.Angles.X;
        _yaw = pose.Angles.Y;
        _roll = pose.Angles.Z;
        _focus = pose.Target;
        if (EditorInput)
        {
            var ground = new Vector2(_focus.X, _focus.Z).LimitLength(CreatorPanRadius);
            _focus = new(ground.X, Mathf.Clamp(_focus.Y, CreatorMinimumFocusHeight, CreatorMaximumFocusHeight), ground.Y);
        }
        _distance = pose.Dolly;
        _camera.Fov = pose.Fov;
        UpdateEditorProjection();
        UpdateCamera();
    }
}
