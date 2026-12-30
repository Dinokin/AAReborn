using AAReborn.Rendering;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const ulong MaximumFocusClickMilliseconds = 200;
    private const float MaximumFocusClickMovement = 5;
    private static readonly CameraFocusPoint[] FocusPoints = Enum.GetValues<CameraFocusPoint>();
    private TextureRect? _cameraMarker;
    private bool _cameraMarkerActive;
    private Vector2 _focusClickPosition;
    private ulong _focusClickStarted;
    private bool _focusPointerDown;

    private bool HandleFocusClick(InputEventMouseButton click)
    {
        if (click.Pressed)
        {
            _focusPointerDown = !_touchAim.HasValue && GameSettings.Instance.GetValue("system", "click_to_move_focus").AsBool() && GetViewport().GuiGetHoveredControl() == this;
            _focusClickStarted = Time.GetTicksMsec();
            _focusClickPosition = click.Position;

            return false;
        }

        bool selecting = _focusPointerDown;
        _focusPointerDown = false;

        if (!selecting || !GameSettings.Instance.GetValue("system", "click_to_move_focus").AsBool() || Time.GetTicksMsec() - _focusClickStarted > MaximumFocusClickMilliseconds || click.Position.DistanceTo(_focusClickPosition) > MaximumFocusClickMovement)
            return false;

        Vector3? focusTarget = null;
        float nearest = float.PositiveInfinity;
        float fovTangent = Mathf.Tan(Mathf.DegToRad(_camera.Fov) * 0.5f);
        float near = _camera.Near;
        Vector2 renderSize = _camera.GetViewport().GetVisibleRect().Size;
        Vector2 logicalScale = Size / renderSize;

        Span<Vector3?> positions = stackalloc Vector3?[FocusPoints.Length];

        foreach (bool initiator in (ReadOnlySpan<bool>)
        [
            true,
            false
        ])
        {
            _motion.ParticipantFocusPoints(initiator, FocusPoints, positions);

            foreach (Vector3? candidate in positions)
            {
                if (candidate is not { } position || _camera.IsPositionBehind(position))
                    continue;

                Vector2 projected = _camera.UnprojectPosition(position) * logicalScale;
                float distance = click.Position.DistanceTo(projected);
                float depth = -_camera.ToLocal(position).Z;

                if (depth < near)
                    continue;

                float radius = Size.Y / (fovTangent * depth) * 0.5f;

                if (distance <= radius && distance < nearest)
                {
                    nearest = distance;
                    focusTarget = position;
                }
            }
        }

        if (focusTarget is not { } selected)
            return false;

        _cameraMarkerActive = false;

        GameCameraPose pose = _cameraPose with
        {
            Target = selected
        };

        ApplyCamera(pose);

        return true;
    }

    private bool HandleCameraShortcut(InputEventKey keyEvent)
    {
        if (keyEvent.CtrlPressed || keyEvent.AltPressed || keyEvent.MetaPressed)
            return false;

        Key code = GameCameraShortcuts.Code(keyEvent);

        if (!keyEvent.Echo && DisplayShortcuts.Toggle(code))
            return true;

        CameraFocusPoint? focus = code switch
        {
            Key.Q => CameraFocusPoint.Head,
            Key.W => CameraFocusPoint.Chest,
            Key.E => CameraFocusPoint.Pelvis,
            _ => null
        };

        GameCameraPose pose;

        if (focus is { } point)
        {
            if (keyEvent.Echo || keyEvent.ShiftPressed)
                return false;

            bool initiatorFirst = Session.OriginalFirstIsInitiator(_playerSeat);

            if (_motion.FocusPoint(point, initiatorFirst) is not { } focusTarget)
                return false;

            pose = _cameraPose with
            {
                Target = focusTarget
            };
        }
        else
        {
            CameraShortcut command = GameCameraShortcuts.Command(code);

            if (command == CameraShortcut.None)
                return false;

            pose = GameCameraShortcuts.Apply(_cameraPose, _resetCamera, command);
        }

        _cameraMarkerActive = true;
        ApplyCamera(pose);

        return true;
    }

    private void RefreshCameraMarker()
    {
        if (!_cameraMarkerActive || !GameSettings.Instance.GetValue("system", "show_focus_point").AsBool())
        {
            _cameraMarker?.Hide();

            return;
        }

        if (_cameraMarker is null)
        {
            _cameraMarker = new TextureRect
            {
                Name = "CameraFocus",
                Texture = CharacterPreview.LoadCameraCenter(),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = MouseFilterEnum.Ignore
            };

            AddChild(_cameraMarker);
        }

        float halfFov = Mathf.DegToRad(_cameraPose.Fov) * 0.5f;
        float diameter = Size.Y / (Mathf.Tan(halfFov) * _cameraPose.Dolly);
        _cameraMarker.Size = new Vector2(diameter, diameter);
        _cameraMarker.Position = (Size - _cameraMarker.Size) * 0.5f;
        _cameraMarker.Show();
    }
}