using Godot;
using AAReborn.Characters.Rendering.HighDetail;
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
        if (!_cameraControl)
        {
            return false;
        }

        bool handled = false;
        foreach (var preview in GetChildren().OfType<CharacterPreview>())
        {
            if (!preview.PreviewAvailable || !preview.Visible)
            {
                continue;
            }

            if (input is InputEventKey keyEvent)
            {
                if (preview.HandleRenderingShortcut(keyEvent))
                {
                    return true;
                }

                handled |= preview.HandleCameraShortcut(keyEvent);
            }
            else if (input is InputEventMouse)
            {
                preview._GuiInput(input);
                handled = true;
            }
        }

        return handled;
    }

    public override void _Notification(int what)
    {
        if (what is (int)NotificationDisabled or (int)NotificationApplicationFocusOut)
        {
            _cameraControl = false;
        }
    }
}
