using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private const float JointRadius = 6;
    private const float FingerRadius = 3.5f;
    private static readonly Color MarkerFill = new(1, 1, 1, .84f);
    private static readonly Color MarkerOutline = new(.12f, .16f, .17f, .86f);
    private static readonly Color SelectedMarker = new(.48f, .94f, .81f);
    private static readonly string[] MainPhotoJoints =
    [
        "a01_J_Neck_03", "a01_J_Spin_020", "a01_J_Spin_010", "a01_J_Hip_010", "a01_J_Kosi_020",
        "a01_J_ArmL_01", "a01_J_UdeL_01", "a01_J_HandL_01",
        "a01_J_ArmR_01", "a01_J_UdeR_01", "a01_J_HandR_01",
        "a01_J_UplegL_010", "a01_J_LegL_01", "a01_J_FootL_02",
        "a01_J_UplegR_010", "a01_J_LegR_01", "a01_J_FootR_02"
    ];
    private static readonly string[] FingerBones = ["Hito", "Naka", "Kusuri", "Ko", "Oya"];
    private readonly record struct PhotoMarker(string Bone, int Index, float Radius);
    private readonly List<PhotoMarker> _jointMarkers = [];
    private Control? _photoMarkers;
    private Skeleton3D? _markerRig;
    private ulong _markerVersion;
    private string? _markerSelection;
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

    private static char SelectedHand(string bone)
    {
        if (!bone.StartsWith("a01_J_", StringComparison.Ordinal))
            return default;

        var part = bone.AsSpan("a01_J_".Length);
        int separator = part.IndexOf('_');
        if (separator < 2 || part[separator - 1] is not ('L' or 'R'))
            return default;

        var name = part[..(separator - 1)];
        if (name is "Hand" or "Tekubi")
            return part[separator - 1];
        foreach (string finger in FingerBones)
            if (name.SequenceEqual(finger))
                return part[separator - 1];

        return default;
    }

    private void CollectPhotoMarkers(Skeleton3D rig, string selected)
    {
        ulong version = rig.GetVersion();
        if (rig == _markerRig && version == _markerVersion && selected == _markerSelection)
            return;

        _markerRig = rig;
        _markerVersion = version;
        _markerSelection = selected;
        _jointMarkers.Clear();
        bool includesSelection = false;
        foreach (string bone in MainPhotoJoints)
            Add(bone, JointRadius);

        char side = SelectedHand(selected);
        if (side != default)
            foreach (string finger in FingerBones)
                for (int joint = 1; joint <= 3; joint++)
                    Add($"a01_J_{finger}{side}_0{joint}", FingerRadius);

        if (!includesSelection)
            Add(selected, JointRadius);

        void Add(string bone, float radius)
        {
            int index = rig.FindBone(bone);
            if (index < 0)
                return;
            _jointMarkers.Add(new(bone, index, radius));
            includesSelection |= bone == selected;
        }
    }

    private readonly record struct MarkerView(Transform3D RigToCamera, Projection CameraToClip, Vector2 HalfSize, float Near)
    {
        internal Vector2 Project(Skeleton3D rig, int index)
        {
            var point = RigToCamera * rig.GetBoneGlobalPose(index).Origin;
            if (-point.Z < Near)
                return Vector2.Inf;
            var ndc = CameraToClip * point;
            return HalfSize * new Vector2(1 + ndc.X, 1 - ndc.Y);
        }
    }

    private MarkerView PhotoMarkerView(Skeleton3D rig)
    {
        return new(_camera.GetCameraTransform().AffineInverse() * rig.GlobalTransform, _camera.GetCameraProjection(), Size / 2, _camera.Near);
    }

    private void DrawPhotoMarkers()
    {
        if (PhotoBone is not { } selected || PhotoSkeleton is not { } rig)
            return;

        CollectPhotoMarkers(rig, selected);
        var view = PhotoMarkerView(rig);
        foreach (var marker in _jointMarkers)
        {
            var center = view.Project(rig, marker.Index);
            if (!center.IsFinite())
                continue;
            _photoMarkers!.DrawCircle(center, marker.Radius + 1, MarkerOutline, antialiased: true);
            _photoMarkers.DrawCircle(center, marker.Radius, marker.Bone == selected ? SelectedMarker : MarkerFill, antialiased: true);
        }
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
        CollectPhotoMarkers(rig, selected);
        var view = PhotoMarkerView(rig);
        float nearest = float.PositiveInfinity;
        string? picked = null;
        foreach (var marker in _jointMarkers)
        {
            float distance = point.DistanceSquaredTo(view.Project(rig, marker.Index));
            float radius = marker.Radius + 2;
            if (distance <= radius * radius && distance < nearest)
            {
                nearest = distance;
                picked = marker.Bone;
            }
        }
        if (picked is null)
            return false;

        if (!inverse)
            PhotoBonePicked?.Invoke(picked, ModelRuleTool.Rotate);
        else if (PhotoIkEnd(picked) is { } end)
            PhotoBonePicked?.Invoke(end, ModelRuleTool.Move);

        return true;
    }
}
