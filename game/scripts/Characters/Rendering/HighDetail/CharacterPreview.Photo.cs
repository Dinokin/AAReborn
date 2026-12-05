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
    internal event Action<string>? PhotoBonePicked;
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

    internal void SelectPhotoBone(string? bone)
    {
        FinishRuleDrag();
        PhotoBone = bone;
        if (bone is null)
            _ruleGizmo?.Hide();
        else
        {
            EnsureRuleGizmo();
            _gizmoTool = ModelRuleTool.Rotate;
            UpdateRuleGizmo();
        }
    }

    internal void RotatePhotoBone(Vector3 radians)
    {
        if (PhotoBone is not { } bone)
            return;

        var local = PhotoJoints.GetValueOrDefault(bone, Transform3D.Identity);
        var rotation = Basis.FromEuler(radians);
        PhotoJoints[bone] = new(rotation.ScaledLocal(local.Basis.Scale), local.Origin);
        if (PhotoMirrorBone is { } opposite)
        {
            var reflected = Basis.FlipX * rotation * Basis.FlipX;
            var other = PhotoJoints.GetValueOrDefault(opposite, Transform3D.Identity);
            PhotoJoints[opposite] = new(reflected.ScaledLocal(other.Basis.Scale), other.Origin);
        }
        _editorAnimation?.RefreshPose();
        PhotoRotationChanged?.Invoke();
    }

    private bool PickPhotoBone(InputEvent input)
    {
        if (!_photoActive || PhotoBone is null || input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, DoubleClick: true } click || PhotoSkeleton is not { } skeleton)
            return false;
        Vector2 pixel = click.Position * (Vector2)_viewport.Size / Size;
        float best = Mathf.Pow(20 * _viewport.Size.Y / Size.Y, 2);
        string? nearest = null;
        for (int index = 0; index < skeleton.GetBoneCount(); index++)
        {
            string name = skeleton.GetBoneName(index);
            if (CreatorPoserNames.Find(name) is null)
                continue;
            var world = skeleton.ToGlobal(skeleton.GetBoneGlobalPose(index).Origin);
            float distance = _camera.UnprojectPosition(world).DistanceSquaredTo(pixel);
            if (!_camera.IsPositionBehind(world) && distance < best)
            {
                nearest = name;
                best = distance;
            }
        }
        if (nearest is not null)
            PhotoBonePicked?.Invoke(nearest);
        return nearest is not null;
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
