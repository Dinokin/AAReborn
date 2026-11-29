using Godot;
using AAReborn.Rendering;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private bool _cameraControl;

    private bool HandleConversationCameraInput(InputEvent input)
    {
        if (input is InputEventKey space && GameCameraShortcuts.Code(space) == Key.Space)
        {
            _cameraControl = space.Pressed && IsVisibleInTree();

            return IsVisibleInTree() && _subjects is null && _meetingMap is null;
        }
        if (!IsVisibleInTree() || _subjects is not null || _meetingMap is not null)
        {
            return false;
        }
        if (!_cameraControl || !_preview.HasVisibleModel)
            return false;

        if (input is InputEventKey keyEvent)
            return _preview.HandleViewShortcut(keyEvent);

        if (input is not InputEventMouse)
            return false;

        _preview._GuiInput(input);

        return true;
    }

    public override void _Notification(int what)
    {
        if (what is (int)NotificationDisabled or (int)NotificationApplicationFocusOut)
        {
            _cameraControl = false;
        }
    }
}
