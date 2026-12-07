using AAReborn.Characters.Rendering.Shared;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Appearance;
using AAReborn.Rendering;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private bool _photoActive;
    private float _photoEyes = CharacterFaceAnimation.OpennessCap;
    private float _photoMouth;
    private float? _photoTongue;
    private CharacterFaceExpression _photoExpression = NeutralPhotoFace();
    private Action<CharacterFaceExpression, float?>? _setPhotoFace;
    internal Dictionary<string, Transform3D> PhotoJoints { get; } = new(StringComparer.Ordinal);
    internal Skeleton3D? PhotoSkeleton => _model?.GetNodeOrNull<Skeleton3D>("BodyRig");
    internal string? PhotoBone { get; private set; }
    internal event Action<string, ModelRuleTool>? PhotoBonePicked;
    internal event Action? PhotoRotationChanged;
    internal event Action? PhotoCameraMoved;
    internal GameCameraPose PhotoCamera
    {
        get => new(new(_pitch, _yaw, _roll), _focus, _distance, _camera.Fov);
        set { ApplyShortcutCamera(value); }
    }
    internal string? PhotoMirrorBone { get; set; }
    private Vector3 _photoDragStart;
    internal bool PhotoPivotVisible => _creatorPivot?.Visible == true;

    internal void ShowPhotoPivot(bool visible)
    {
        SetCameraMarkerVisible(visible);
    }

    internal float PhotoAnimationFrame => _editorAnimation?.PhotoFrame ?? 0;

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
        var local = joints.GetValueOrDefault(bone, Transform3D.Identity);
        var rotation = Basis.FromEuler(radians);
        joints[bone] = new(rotation.ScaledLocal(local.Basis.Scale), local.Origin);
        if (mirrorBone is { } opposite)
        {
            var reflected = Basis.FlipX * rotation * Basis.FlipX;
            var other = joints.GetValueOrDefault(opposite, Transform3D.Identity);
            joints[opposite] = new(reflected.ScaledLocal(other.Basis.Scale), other.Origin);
        }
    }

    internal static CharacterFaceExpression NeutralPhotoFace()
    {
        return new(0, CharacterFaceAnimation.OpennessCap, 0, CharacterFaceAnimation.OpennessCap, false);
    }

    internal void FramePhotoBackdrop(Rect2 normalizedFrame, float zoom, Vector2 pan)
    {
        if (_backdrop?.Texture is not { } texture)
            return;

        var frame = new Rect2(normalizedFrame.Position * _viewport.Size, normalizedFrame.Size * _viewport.Size);
        var source = texture.GetSize();
        if (!frame.HasArea() || source.X <= 0 || source.Y <= 0)
            return;

        float fit = Mathf.Max(frame.Size.X / source.X, frame.Size.Y / source.Y);
        var scaled = source * (fit * zoom);
        _backdrop.StretchMode = StretchModeEnum.Scale;
        _backdrop.SetAnchorsPreset(LayoutPreset.TopLeft);
        _backdrop.Size = scaled;
        _backdrop.Position = frame.Position - (scaled - frame.Size) * ((pan + Vector2.One) * .5f);
    }

    internal bool PhotoPhysicsPaused { get; private set; }

    internal void SetPhotoPhysicsPaused(bool paused)
    {
        if (PhotoPhysicsPaused == paused)
            return;

        PhotoPhysicsPaused = paused;
        PhysicsServer3D.SpaceSetActive(_viewport.FindWorld3D().Space, !paused);
        SetModelPhysicsPaused(paused);
        if (_accessoryMounts is not null)
            foreach (var mount in _accessoryMounts)
                mount?.SetPhysicsProcess(!paused && mount.Item.Physics);
    }

    private void SetModelPhysicsPaused(bool paused)
    {
        _model?.GetNodeOrNull<CharacterPhysics>("CharacterPhysics")?.SetSimulationPaused(paused);
        _model?.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics")?.SetPhysicsProcess(!paused);
        _model?.GetNodeOrNull<CharacterGlutePhysics>("GlutePhysics")?.SetPhysicsProcess(!paused);
        _editorAnimation?.SetPhysicsProcess(!paused);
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
}
