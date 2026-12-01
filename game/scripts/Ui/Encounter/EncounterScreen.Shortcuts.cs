using Godot;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Rendering;
using AAReborn.Settings;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private static readonly CameraFocusPoint[] FocusPoints = Enum.GetValues<CameraFocusPoint>();
    private TextureRect? _cameraMarker;
    private bool _cameraMarkerActive;
    private const ulong MaximumFocusClickMilliseconds = 200;
    private const float MaximumFocusClickMovement = 5;
    private bool _focusPointerDown;
    private ulong _focusClickStarted;
    private Vector2 _focusClickPosition;

    private bool HandleFocusClick(InputEventMouseButton click)
    {
        if (click.Pressed)
        {
            _focusPointerDown = GameSettings.Instance.GetValue("system", "click_to_move_focus").AsBool() && GetViewport().GuiGetHoveredControl() == this;
            _focusClickStarted = Time.GetTicksMsec();
            _focusClickPosition = click.Position;

            return false;
        }

        bool selecting = _focusPointerDown;
        _focusPointerDown = false;
        if (!selecting || !GameSettings.Instance.GetValue("system", "click_to_move_focus").AsBool() ||
            Time.GetTicksMsec() - _focusClickStarted > MaximumFocusClickMilliseconds ||
            click.Position.DistanceTo(_focusClickPosition) > MaximumFocusClickMovement)
        {
            return false;
        }

        Vector3? focusTarget = null;
        float nearest = float.PositiveInfinity;
        float fovTangent = Mathf.Tan(Mathf.DegToRad(_camera.Fov) * 0.5f);
        float near = _camera.Near;
        var renderSize = _camera.GetViewport().GetVisibleRect().Size;
        var logicalScale = (Vector2)FrameSize / renderSize;
        foreach (bool initiator in (ReadOnlySpan<bool>)[true, false])
        {
            foreach (var point in FocusPoints)
            {
                if (_motion.ParticipantFocusPoint(point, initiator) is not { } position || _camera.IsPositionBehind(position))
                {
                    continue;
                }

                var projected = _camera.UnprojectPosition(position) * logicalScale;
                float distance = click.Position.DistanceTo(projected);
                float depth = -_camera.ToLocal(position).Z;
                if (depth < near)
                {
                    continue;
                }

                float radius = FrameSize.Y / (fovTangent * depth) * 0.5f;
                if (distance <= radius && distance < nearest)
                {
                    nearest = distance;
                    focusTarget = position;
                }
            }
        }
        if (focusTarget is not { } selected)
        {
            return false;
        }

        _cameraMarkerActive = false;
        var pose = _cameraPose with
        {
            Target = selected
        };
        ApplyCamera(pose);

        return true;
    }

    private bool HandleCameraShortcut(InputEventKey keyEvent)
    {
        if (keyEvent.CtrlPressed || keyEvent.AltPressed || keyEvent.MetaPressed)
        {
            return false;
        }

        Key code = GameCameraShortcuts.Code(keyEvent);
        if (!keyEvent.Echo && DisplayShortcuts.Toggle(code))
        {
            return true;
        }

        CameraFocusPoint? focus = code switch
        {
            Key.Q => CameraFocusPoint.Head,
            Key.W => CameraFocusPoint.Chest,
            Key.E => CameraFocusPoint.Pelvis,
            _ => null,
        };
        GameCameraPose pose;
        if (focus is { } point)
        {
            if (keyEvent.Echo || keyEvent.ShiftPressed)
            {
                return false;
            }

            bool initiatorFirst = Session.OriginalFirstIsInitiator(_playerSeat);
            if (_motion.FocusPoint(point, initiatorFirst) is not { } focusTarget)
            {
                return false;
            }

            pose = _cameraPose with
            {
                Target = focusTarget
            };
        }
        else
        {
            CameraShortcut command = GameCameraShortcuts.Command(code);
            if (command == CameraShortcut.None)
            {
                return false;
            }

            pose = GameCameraShortcuts.Apply(_cameraPose, _resetCamera, command);
        }

        _cameraMarkerActive = true;
        ApplyCamera(pose);

        return true;
    }

    private void AddCameraMarker()
    {
        _cameraMarker = new TextureRect
        {
            Name = "CameraFocus",
            Texture = CharacterPreview.LoadCameraCenter(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
        };
        AddChild(_cameraMarker);
        RefreshCameraMarker();
    }

    private void RefreshCameraMarker()
    {
        if (_cameraMarker is not { } marker)
        {
            return;
        }

        float halfFov = Mathf.DegToRad(_cameraPose.Fov) * 0.5f;
        float diameter = FrameSize.Y / (Mathf.Tan(halfFov) * _cameraPose.Dolly);
        marker.Size = new Vector2(diameter, diameter);
        marker.Position = ((Vector2)FrameSize - marker.Size) * 0.5f;
        marker.Visible = _cameraMarkerActive && GameSettings.Instance.GetValue("system", "show_focus_point").AsBool();
    }
}
