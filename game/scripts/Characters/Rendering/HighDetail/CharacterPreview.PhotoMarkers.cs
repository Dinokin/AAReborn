using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private readonly PhotoJointMarkers _jointMarkers = new();
    private Control? _photoMarkers;
    private MouseButton _markerButton;
    private int? _markerTouch;

    private void ShowPhotoMarkers()
    {
        if (_photoMarkers is null)
        {
            _photoMarkers = new Control { Name = "PhotoJointMarkers", MouseFilter = MouseFilterEnum.Ignore };
            AddChild(_photoMarkers);
            _photoMarkers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _photoMarkers.Draw += DrawPhotoMarkers;
        }
        _photoMarkers.Show();
        _photoMarkers.QueueRedraw();
    }

    private void DrawPhotoMarkers()
    {
        if (PhotoBone is { } selected && PhotoSkeleton is { } rig)
            _jointMarkers.Draw(_photoMarkers!, rig, _camera, selected);
    }

    private bool PickPhotoBone(InputEvent input)
    {
        if (!_photoActive || PhotoBone is not { } selected || _mouseModeBeforeDrag.HasValue || IsRuleDragging)
            return false;

        if (input is InputEventScreenTouch touch)
        {
            if (!touch.Pressed || touch.Canceled)
            {
                if (_markerTouch != touch.Index)
                    return false;
                _markerTouch = null;
                return true;
            }
            if (_cameraTouch.Active || _markerTouch.HasValue || !SelectMarker(touch.Position, selected, touch.DoubleTap))
                return false;
            _markerTouch = touch.Index;
            return true;
        }
        if (input is InputEventScreenDrag drag && _markerTouch == drag.Index)
            return true;
        if (_markerTouch.HasValue && input is InputEventMouse && input.Device == InputEvent.DeviceIdEmulation)
            return true;
        if (_markerButton != MouseButton.None)
        {
            if (input is InputEventMouseButton release && !release.Pressed && release.ButtonIndex == _markerButton)
            {
                _markerButton = MouseButton.None;
                return true;
            }
            if (input is InputEventMouseMotion motion)
            {
                if ((motion.ButtonMask & CameraDragButtons) != 0)
                    return true;
                _markerButton = MouseButton.None;
            }
        }
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right, Pressed: true } click ||
            !SelectMarker(click.Position, selected, click.ButtonIndex == MouseButton.Right))
            return false;

        _markerButton = click.ButtonIndex;
        return true;
    }

    private bool SelectMarker(Vector2 point, string selected, bool inverse)
    {
        if (PhotoSkeleton is not { } rig)
            return false;
        string? picked = _jointMarkers.Pick(point, rig, new(_camera, Size), selected);
        if (picked is null)
            return false;

        if (!inverse)
            PhotoBonePicked?.Invoke(picked, ModelRuleTool.Rotate);
        else if (PhotoLimbIk.PhotoIkEnd(picked) is { } end)
            PhotoBonePicked?.Invoke(end, ModelRuleTool.Move);

        return true;
    }
}
