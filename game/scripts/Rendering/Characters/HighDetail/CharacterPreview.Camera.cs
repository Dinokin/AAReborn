using AAReborn.AssetLoading;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview
{
    internal const float NativeVerticalFovRadians = 0.4f;
    private const float CameraTranslationSensitivity = 0.1f;
    private const float MinimumCameraDistance = 10;
    private const float MaximumCameraDistance = 80;
    private const int CameraWheelStep = 2;
    private const float CreatorOrbitRadiansPerPixel = 0.25f * Mathf.Pi / 180f;
    private const float CreatorWheelDistanceFactor = 0.9f;
    private const float MaximumFocusHeight = 22;
    private const float MaximumFocusRadius = 1.6f;
    private const float CreatorPanRadius = 12;
    private const float CreatorPivotDiameter = 2;
    private const float CreatorMinimumFocusHeight = -4;
    private const float CreatorMaximumFocusHeight = 28;
    private const MouseButtonMask CameraDragButtons = MouseButtonMask.Left | MouseButtonMask.Right;
    internal const float CameraNearPlane = 0.1f;
    internal const float CameraFarPlane = 200;
    internal const float CreatorFocusHeight = 10.5f;
    internal const float FullBodyAspect = 0.85f;
    internal const float CreatorCameraDistance = 58;
    private const float HeadFocusHeight = 18;
    private const float HeadCameraDistance = 10;
    private const int MinimumViewportDimension = 2;
    private const float ConversationFocusHeight = 17;
    private const float DefaultFocusHeight = 11;
    private const float ConversationCameraDistance = 29;
    private const float DefaultCameraDistance = 60;

    private static readonly string[] TorsoBones =
    [
        "a01_J_Neck_01",
        "a01_J_ArmL_01",
        "a01_J_ArmR_01",
        "a01_J_Kosi_020"
    ];

    private static readonly string[] KneeBones =
    [
        "a01_J_LegL_01",
        "a01_J_LegR_01"
    ];

    private static readonly string[] LowerBodyBones =
    [
        "a01_J_Hip_010",
        "a01_J_UplegL_010",
        "a01_J_UplegR_010",
        .. KneeBones
    ];

    private static readonly string[] LegBones =
    [
        .. KneeBones,
        "a01_J_FootL_03",
        "a01_J_FootR_03",
        "a01_J_ToesL_01",
        "a01_J_ToesR_01"
    ];

    private static readonly string[] FullBodyBones =
    [
        .. TorsoBones,
        .. LegBones,
        "a01_J_UdeL_01",
        "a01_J_UdeR_01",
        "a01_J_NakaL_03",
        "a01_J_NakaR_03"
    ];

    private readonly Camera3D _camera;
    private GameCameraPose? _conversationResetCamera;
    private Sprite3D? _creatorPivot;
    private float _distance;
    private Rect2 _editorArea;
    private Vector3 _focus;
    private OutfitView? _framedView;
    private float _pitch;
    private float _roll;
    private float _yaw;

    internal void ResizeEditorViewport(Rect2 area)
    {
        if (!IsInsideTree())
            return;

        Vector2 scale = GetWindow().GetFinalTransform().Scale;
        float pixels = Mathf.Min(scale.X, scale.Y);
        float pixelWidth = Size.X * pixels;
        int roundedWidth = Mathf.RoundToInt(pixelWidth);
        int width = Math.Max(MinimumViewportDimension, roundedWidth);
        float pixelHeight = Size.Y * pixels;
        int roundedHeight = Mathf.RoundToInt(pixelHeight);
        int height = Math.Max(MinimumViewportDimension, roundedHeight);
        _viewport.Size = new Vector2I(width, height);
        _editorArea = area;
        UpdateEditorProjection();
    }

    private void UpdateEditorProjection()
    {
        if (!_editorArea.HasArea())
            return;

        // Reserve room for outstretched arms without changing the orbit or the user's zoom.
        float frameHeight = Mathf.Min(_editorArea.Size.Y, _editorArea.Size.X / FullBodyAspect);
        float unitsPerPixel = 2 * _camera.Near * Mathf.Tan(Mathf.DegToRad(_camera.Fov) * .5f) / frameHeight;
        Vector2 offset = (_editorArea.GetCenter() - Size * .5f) * new Vector2(-1, 1);
        _camera.SetFrustum(Size.Y * unitsPerPixel, offset * unitsPerPixel, _camera.Near, _camera.Far);
    }

    private void ReframeOutfit()
    {
        if (!_photoActive && _framedView is { } view)
            FrameOutfit(view);
    }

    internal void FrameOutfit(OutfitView view)
    {
        const float fullPadding = 1.15f;
        const float torsoPadding = 1.32f;
        const float lowerPadding = 1.2f;
        const float legsPadding = 1.5f;
        const float facePadding = 1.65f;

        if (EditorInput || view == OutfitView.Face)
            _yaw = 0;

        _pitch = 0;
        var orbit = Basis.FromEuler(new Vector3(_pitch, _yaw, _roll));
        Basis toCamera = orbit.Transposed();
        CharacterSkeleton? rig = PhotoSkeleton;
        Transform3D bodyTransform = rig?.GlobalTransform ?? Transform3D.Identity;
        Aabb? bounds = null;
        ReadOnlySpan<string> bones;
        float padding;

        switch (view)
        {
            case OutfitView.Full:
                bones = FullBodyBones;
                padding = fullPadding;

                break;
            case OutfitView.Face:
                bones = [];
                padding = facePadding;

                break;
            case OutfitView.Upper:
                bones = TorsoBones;
                padding = torsoPadding;

                break;
            case OutfitView.Lower:
                bones = LowerBodyBones;
                padding = lowerPadding;

                break;
            case OutfitView.Legs:
                bones = LegBones;
                padding = legsPadding;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(view));
        }

        const int headCapacity = 2;
        bool includeHead = view is OutfitView.Full or OutfitView.Face;
        Span<CharacterSkeleton.JointPose> joints = stackalloc CharacterSkeleton.JointPose[bones.Length + (includeHead ? headCapacity : 0)];
        var count = 0;
        var headCount = 0;

        if (rig is not null)
        {
            if (includeHead && rig.FindBone("Null_kao") is >= 0 and var face)
            {
                joints[count++] = new CharacterSkeleton.JointPose(face, default);

                if (rig.FindBone("a01_J_Neck_02") is >= 0 and var neck)
                    joints[count++] = new CharacterSkeleton.JointPose(neck, default);

                headCount = count;
            }

            foreach (string name in bones)
            {
                if (rig.FindBone(name) is >= 0 and var index)
                    joints[count++] = new CharacterSkeleton.JointPose(index, default);
            }

            if (count > 0)
                rig.ReadGlobals(joints[..count]);
        }

        if (includeHead)
        {
            // Wardrobe can omit the glasses anchor. Null_kao follows the face on the body rig.
            const float defaultHeadRadius = 1.3f;
            Vector3 center = headCount > 0 ? bodyTransform * joints[0].Local.Origin : Vector3.Up * HeadFocusHeight;
            Vector3 eyes = ConversationTarget(EyeTargetFrame) ?? center;
            float radius = headCount == headCapacity ? center.DistanceTo(bodyTransform * joints[1].Local.Origin) : defaultHeadRadius;
            Expand(eyes + Vector3.Up * radius);
            Expand(eyes - Vector3.Up * radius);
        }

        for (int index = headCount; index < count; index++)
            Expand(bodyTransform * joints[index].Local.Origin);

        if (bounds is { } section && section.Size != Vector3.Zero)
        {
            float aspect = EditorInput ? FullBodyAspect : _viewport.Size.Aspect();
            float span = Mathf.Max(section.Size.Y, section.Size.X / aspect);
            float halfFov = Mathf.DegToRad(_camera.Fov) * .5f;
            _focus = orbit * section.GetCenter();
            _distance = Mathf.Clamp(span * padding / (2 * Mathf.Tan(halfFov)) + section.Size.Z * .5f, MinimumCameraDistance, MaximumCameraDistance);
        }
        else
        {
            _focus = Vector3.Up * (EditorInput ? CreatorFocusHeight : DefaultFocusHeight);
            _distance = EditorInput ? CreatorCameraDistance : DefaultCameraDistance;
        }

        UpdateCamera();
        _framedView = view;

        void Expand(Vector3 position)
        {
            Vector3 point = toCamera * position;
            bounds = bounds?.Expand(point) ?? new Aabb(point, Vector3.Zero);
        }
    }

    internal void FrameHead()
    {
        // DEVIATION: the fixed Creator target could miss the face; frame the posed eyes when the rig supplies them.
        _focus = ConversationTarget(EyeTargetFrame) ?? new Vector3(0, HeadFocusHeight, 0);
        _yaw = _pitch = 0;
        _distance = HeadCameraDistance;
        UpdateCamera();
    }

    private void OrbitCamera(Vector2 radians)
    {
        _yaw = (_yaw + radians.X) % Mathf.Tau;
        _pitch = (_pitch + radians.Y) % Mathf.Tau;
    }

    internal void ResetCamera()
    {
        if (_conversation && _conversationResetCamera is { } pose)
        {
            ApplyCameraPose(pose);

            return;
        }

        _camera.Fov = Mathf.RadToDeg(NativeVerticalFovRadians);
        UpdateEditorProjection();
        SetCameraMarkerVisible(false);
        _yaw = _pitch = 0;
        _roll = 0;

        if (WardrobeEditor)
        {
            FrameOutfit(OutfitView.Full);

            return;
        }

        _focus = Vector3.Up * (_conversation ? ConversationFocusHeight : DefaultFocusHeight);
        _distance = _conversation ? ConversationCameraDistance : DefaultCameraDistance;
        UpdateCamera();
    }

    private void ApplyCameraPose(GameCameraPose pose)
    {
        _pitch = pose.Angles.X;
        _yaw = pose.Angles.Y;
        _roll = pose.Angles.Z;
        _focus = pose.Target;

        if (EditorInput)
        {
            Vector2 ground = new Vector2(_focus.X, _focus.Z).LimitLength(CreatorPanRadius);
            _focus = new Vector3(ground.X, Mathf.Clamp(_focus.Y, CreatorMinimumFocusHeight, CreatorMaximumFocusHeight), ground.Y);
        }

        _distance = pose.Dolly;
        _camera.Fov = pose.Fov;
        UpdateEditorProjection();
        UpdateCamera();
    }

    private void SetCameraMarkerVisible(bool dragging)
    {
        if (_creatorPivot is not null)
            _creatorPivot.Visible = dragging && (GameSettings.Instance?.GetValue("system", "show_focus_point").AsBool() ?? true);
    }

    private void UpdateCamera()
    {
        _framedView = null;

        if (_photoActive)
            PhotoCameraMoved?.Invoke();

        var angles = new Vector3(_pitch, _yaw, _roll);
        var orbit = Basis.FromEuler(angles);
        Vector3 cameraPosition = _focus + orbit.Z * _distance;
        _camera.Transform = new Transform3D(orbit, cameraPosition);

        if (_creatorPivot is not null)
            _creatorPivot.Position = _focus;
    }

    private void TranslateFocus(Vector2 delta)
    {
        var angles = new Vector3(0, _yaw, 0);
        Vector3 horizontal = Basis.FromEuler(angles) * new Vector3(delta.X, 0, delta.Y);
        float groundX = _focus.X + horizontal.X;
        float groundY = _focus.Z + horizontal.Z;
        // DEVIATION: Creator uses wider pan bounds so the pivot can reach an outstretched hand.
        Vector2 ground = new Vector2(groundX, groundY).LimitLength(EditorInput ? CreatorPanRadius : MaximumFocusRadius);

        _focus.X = ground.X;
        _focus.Z = ground.Y;
    }

    private void TranslateCamera(Vector2 delta)
    {
        float distance = _distance + delta.X;
        _distance = Mathf.Clamp(distance, MinimumCameraDistance, MaximumCameraDistance);
        float height = _focus.Y - delta.Y;
        _focus.Y = EditorInput ? Mathf.Clamp(height, CreatorMinimumFocusHeight, CreatorMaximumFocusHeight) : Mathf.Clamp(height, 0, MaximumFocusHeight);
    }

    internal static Texture2D? LoadCameraCenter()
    {
        try
        {
            if (Assets.Instance.ReadMember("base", "centerXX.xx") is not { } markerModelBytes || !Assets.Instance.ReadModel(markerModelBytes).Textures.TryGetValue("Target.tga", out byte[]? markerTextureBytes))
                return null;

            using var image = new Image();

            return image.LoadTgaFromBuffer(markerTextureBytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            var markerLoadFailureMessage = $"Could not load the wardrobe camera marker. {error.Message}";
            Assets.Log?.Warn(markerLoadFailureMessage);

            return null;
        }
    }

    internal enum OutfitView
    {
        Full,
        Face,
        Upper,
        Lower,
        Legs
    }
}