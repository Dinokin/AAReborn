using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using AAReborn.Rendering;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private static readonly NodePath BodyRigPath = new("BodyRig");
    private bool _photoActive;
    private Vector3 _photoDragStart;
    private CharacterFaceExpression _photoExpression = NeutralPhotoFace();
    private float _photoEyes = CharacterFaceAnimation.OpennessCap;
    private float _photoMouth;
    private float? _photoTongue;
    private Action<CharacterFaceExpression, float?>? _setPhotoFace;
    internal Dictionary<string, Transform3D> PhotoJoints { get; } = new(StringComparer.Ordinal);
    private CharacterSkeleton? PhotoSkeleton => _model?.GetNodeOrNull<CharacterSkeleton>(BodyRigPath);
    internal string? PhotoBone { get; private set; }

    internal GameCameraPose PhotoCamera
    {
        get => new(new Vector3(_pitch, _yaw, _roll), _focus, _distance, _camera.Fov);
        set => ApplyShortcutCamera(value);
    }

    internal string? PhotoMirrorBone { get; set; }
    internal bool PhotoPivotVisible => _creatorPivot?.Visible == true;

    internal float PhotoAnimationFrame => _editorAnimation?.PhotoFrame ?? 0;

    internal bool PhotoPhysicsPaused { get; private set; }
    internal event Action<string, ModelRuleTool>? PhotoBonePicked;
    internal event Action? PhotoRotationChanged;
    internal event Action? PhotoCameraMoved;

    internal bool CollectPhotoJoints(List<PhotoJointChoice> names, string selected)
    {
        names.Clear();

        if (PhotoSkeleton is not { } skeleton)
            return false;

        for (int index = 0, count = skeleton.GetBoneCount(); index < count; index++)
        {
            string bone = skeleton.GetBoneName(index);
            string? label = CreatorPoserNames.Find(bone);

            if (label is not null || JointMarkers.ShowAll || bone == selected)
                names.Add(new PhotoJointChoice(label ?? bone, bone));
        }

        return true;
    }

    internal void ApplyPhotoPose(AauPhotoPose pose)
    {
        if (pose.Clip is { } clip && (uint)clip > (uint)LastEditorPoseNumber)
            throw new InvalidDataException("This pose uses a base animation unavailable on this character.");

        PhotoJoints.Clear();

        if (PhotoSkeleton is { } skeleton)
            foreach ((string bone, Transform3D transform) in pose.Joints)
            {
                if (skeleton.FindBone(bone) >= 0)
                    PhotoJoints.Add(bone, transform);
            }

        ApplyEditorPose(pose.Clip ?? EditorPoseNumber, true, pose.Frame);
    }

    internal void ShowPhotoPivot(bool visible)
    {
        SetCameraMarkerVisible(visible);
    }

    internal void SelectPhotoBone(string? bone, ModelRuleTool tool = ModelRuleTool.Rotate)
    {
        FinishRuleDrag();
        PhotoBone = bone;

        if (bone is null)
        {
            _ruleGizmo?.Hide();

            if (_photoMarkers is not null)
                JointMarkers.Hover(null, _photoMarkers);

            _photoMarkers?.Hide();
            _markerButton = MouseButton.None;
            _markerTouch = null;
        }
        else
        {
            EnsureRuleGizmo();
            ShowPhotoMarkers();
            _gizmoTool = tool;
            UpdateRuleGizmo();
        }
    }

    internal void RotatePhotoBone(Vector3 radians)
    {
        if (PhotoBone is not { } bone)
            return;

        RotateJoint(PhotoJoints, bone, PhotoMirrorBone, radians);
        _editorAnimation?.RefreshPose();
        PhotoRotationChanged?.Invoke();
    }

    internal static void RotateJoint(Dictionary<string, Transform3D> joints, string bone, string? mirrorBone, Vector3 radians)
    {
        NativeAnimation.RotatePhoto(joints, bone, mirrorBone, radians);
    }

    internal static CharacterFaceExpression NeutralPhotoFace() => new(0, CharacterFaceAnimation.OpennessCap, 0, CharacterFaceAnimation.OpennessCap, false);

    internal void FramePhotoBackdrop(Rect2 normalizedFrame, float zoom, Vector2 pan)
    {
        if (_backdrop?.Texture is not { } texture)
            return;

        var frame = new Rect2(normalizedFrame.Position * _viewport.Size, normalizedFrame.Size * _viewport.Size);
        Vector2 source = texture.GetSize();

        if (!frame.HasArea() || source.X <= 0 || source.Y <= 0)
            return;

        float fit = Mathf.Max(frame.Size.X / source.X, frame.Size.Y / source.Y);
        Vector2 scaled = source * (fit * zoom);
        _backdrop.StretchMode = StretchModeEnum.Scale;
        _backdrop.SetAnchorsPreset(LayoutPreset.TopLeft);
        _backdrop.Size = scaled;
        _backdrop.Position = frame.Position - (scaled - frame.Size) * ((pan + Vector2.One) * .5f);
    }

    internal void SetPhotoPhysicsPaused(bool paused)
    {
        if (PhotoPhysicsPaused == paused)
            return;

        PhotoPhysicsPaused = paused;
        PhysicsServer3D.SpaceSetActive(_viewport.FindWorld3D().Space, !paused);
        SetModelPhysicsPaused(paused);
    }

    private void SetModelPhysicsPaused(bool paused)
    {
        _model?.GetNodeOrNull<CharacterPhysics>("CharacterPhysics")?.SetSimulationPaused(paused);
        _editorAnimation?.SetProcess(!paused);
    }

    internal void PhotoMode(bool active)
    {
        _photoActive = active;

        if (!active)
        {
            SetPhotoPhysicsPaused(false);
            SelectPhotoBone(null);
            _setPhotoFace?.Invoke(NeutralPhotoFace(), null);
        }

        ApplyPhotoSettings();
        _editorAnimation?.RefreshPose();
    }

    internal void PhotoFace(CharacterFaceExpression expression, float eyes, float mouth, float? tongue)
    {
        if (expression != _photoExpression || tongue != _photoTongue)
            _setPhotoFace?.Invoke(expression, tongue);

        _photoExpression = expression;
        _photoTongue = tongue;
        _photoEyes = eyes;
        _photoMouth = mouth;
        _animateFace?.Invoke(eyes, mouth, 0);
    }

    private void ApplyPhotoSettings()
    {
        if (_editorAnimation is not null)
            _editorAnimation.PhotoJoints = _photoActive ? PhotoJoints : null;

        if (_photoActive && _photoTongue.HasValue)
            _setPhotoFace?.Invoke(_photoExpression, _photoTongue);
    }

    internal readonly record struct PhotoJointChoice(string Label, string Bone);
}