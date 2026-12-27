using Godot;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview
{
    internal bool HandleViewShortcut(InputEventKey keyEvent) => HandleRenderingShortcut(keyEvent) || HandleCameraShortcut(keyEvent);

    internal bool HandleRenderingShortcut(InputEventKey keyEvent)
    {
        if (!CameraShortcutsAvailable(keyEvent) || keyEvent.Echo)
            return false;

        Key code = GameCameraShortcuts.Code(keyEvent);

        switch (code)
        {
            case Key.Key1:
            case Key.Key2:
                return DisplayShortcuts.Toggle(code);
            default:
                return false;
        }
    }

    private bool CameraShortcutsAvailable(InputEventKey keyEvent) => keyEvent.Pressed && !keyEvent.CtrlPressed && !keyEvent.AltPressed && !keyEvent.MetaPressed && HasVisibleModel && !_cardRender && CanProcess() && GetGlobalRect().Intersects(GetViewport().GetVisibleRect()) && GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit);

    internal bool HandleCameraShortcut(InputEventKey keyEvent)
    {
        if (!CameraShortcutsAvailable(keyEvent))
            return false;

        Key code = GameCameraShortcuts.Code(keyEvent);
        CameraShortcut command = GameCameraShortcuts.Command(code);

        if (command == CameraShortcut.None)
            return false;

        var angles = new Vector3(_pitch, _yaw, _roll);
        var currentCameraPose = new GameCameraPose(angles, _focus, _distance, _camera.Fov);
        float focusHeight = _conversation ? ConversationFocusHeight : DefaultFocusHeight;
        var defaultFocus = new Vector3(0, focusHeight, 0);
        float distance = _conversation ? ConversationCameraDistance : DefaultCameraDistance;
        float fov = Mathf.RadToDeg(NativeVerticalFovRadians);
        var defaultPose = new GameCameraPose(Vector3.Zero, defaultFocus, distance, fov);
        GameCameraPose reset = _conversationResetCamera ?? defaultPose;
        GameCameraPose pose = GameCameraShortcuts.Apply(currentCameraPose, reset, command);
        ApplyCameraPose(pose);

        return true;
    }
}