using Godot;

public partial class CharacterPreview : TextureRect
{
    private const float NativeVerticalFov = 0.4f;
    private const int PreviewViewportWidth = 629;
    private const int PreviewViewportHeight = 584;
    private const float CameraYawSensitivity = 0.01f;
    private const float CameraPitchSensitivity = 0.05f;
    private const float CameraTranslationSensitivity = 0.1f;
    private const float MinimumCameraDistance = 10;
    private const float MaximumCameraDistance = 80;
    private const int CameraWheelStep = 2;
    private const float MaximumFocusHeight = 22;
    private const float MaximumFocusRadius = 1.6f;
    private const float CameraNearPlane = 0.1f;
    private const float CameraFarPlane = 200;
    private const float CreatorFocusHeight = 10.5f;
    private const float CreatorCameraDistance = 58;
    private const float HeadFocusHeight = 18;
    private const float HeadCameraDistance = 10;
    private const int MinimumViewportDimension = 2;
    private const float InitialBlinkDelay = 0.85f;
    private const float ThumbnailFrameScale = 0.6f;
    private const int EyeTargetFrame = 19;
    private const float BlinkClosingSeconds = 0.08f;
    private const float BlinkOpeningSeconds = 0.14f;
    private const float BlinkTotalSeconds = 0.22f;
    private const float MinimumBlinkPauseSeconds = 1.5f;
    private const float BlinkPauseRangeSeconds = 3;
    private const float ConversationFocusHeight = 17;
    private const float DefaultFocusHeight = 11;
    private const float ConversationCameraDistance = 29;
    private const float DefaultCameraDistance = 60;

    private enum CatalogFrame
    {
        Bounds = -1,
        Creator = -2,
        Eyes = -3,
        Brows = -4
    }


    private readonly SubViewport _viewport = new()
    {
        Name = "ModelViewport",
        Size = new Vector2I(PreviewViewportWidth, PreviewViewportHeight),
        OwnWorld3D = true,
        TransparentBg = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
    };
    private readonly Camera3D _camera = new()
    {
        Name = "ModelCamera",
        Fov = Mathf.RadToDeg(NativeVerticalFov),
        Near = CameraNearPlane,
        Far = CameraFarPlane,
        Current = true,
    };
    private readonly Label _unavailable = new()
    {
        Text = "3D preview unavailable",
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        MouseFilter = MouseFilterEnum.Ignore,
    };
    private Node3D? _model;
    private Action<byte[]>? _updatePalette;
    private Action<CharacterAppearanceSettings?>? _updateAppearance;
    private Func<int, bool>? _changeUseCase;
    private Vector3 _focus;
    private float _yaw;
    private float _pitch;
    private float _distance;
    private MeshInstance3D[] _blinkMeshes = [];
    private float _blinkClock;
    private CharacterModel.WardrobeActions? _wardrobeActions;
    private Action<int, CharacterFaceExpression?>? _changeConversationPose;
    private Action<float, float, double>? _animateFace;
    private Action<Func<int, Vector3?>?>? _setGazeTarget;
    private NativeBlink _nativeBlink = new();
    private AudioStreamPlayer? _voice;
    private VoiceMouth? _voiceMouth;
    private bool _conversation;
    private CharacterConversationAnimation? _editorAnimation;
    private Action<bool>? _setEditorLookAtCamera;
    private int _initialEditorClip;
    private int? _editorPoseClip;
    private bool _editorBreathing = true;
    private bool _editorLookAtCamera;
    private bool _editorAnimationPaused;
    private bool _editorPhysics = true;
    private Action<CharacterEditorFace>? _setEditorFace;
    private CharacterEditorFace _editorFace = new();
    private double _editorFaceClock;
    private float _editorEyeOpenness = CharacterFaceAnimation.OpennessCap;
    private uint _dirtyOutfitParts;

    internal IReadOnlyList<CharacterEditorPose> EditorPoses { get; private set; } = [];
    internal int? EditorPoseClip => _editorPoseClip;
    internal CharacterEditorFace EditorFace => _editorFace;
    internal CharacterEditorFaceOptions EditorFaceOptions { get; private set; } = new([], [], []);

    private IReadOnlyList<CharacterMeshPart> _meshParts = [];

    internal IReadOnlyList<CharacterMeshPart> MeshParts
    {
        get
        {
            return _model is null ? _meshParts : CharacterMeshVisibility.Capture(_meshParts, _model);
        }
        private set
        {
            _meshParts = value;
        }
    }

    internal Vector2I RenderSize
    {
        get;
        init;
    } = new(PreviewViewportWidth, PreviewViewportHeight);
    internal bool FixedResolution
    {
        get; init;
    }
    internal Rect2? CameraInputArea
    {
        get; init;
    }
    internal TextureRect? CameraCenterMarker
    {
        get; init;
    }
    internal bool EditorInput
    {
        get; init;
    }
    internal bool PreviewAvailable
    {
        get
        {
            return _model is not null && !_unavailable.Visible;
        }
    }

    internal void FrameCreator()
    {
        _focus = new Vector3(0, CreatorFocusHeight, 0);
        _yaw = _pitch = 0;
        _distance = CreatorCameraDistance;
        UpdateCamera();
    }

    internal void ResizeEditorViewport(Vector2I logicalSize)
    {
        if (!IsInsideTree())
        {
            return;
        }

        var scale = GetWindow().GetFinalTransform().Scale;
        float pixels = Mathf.Min(scale.X, scale.Y);
        float pixelWidth = logicalSize.X * pixels;
        int roundedWidth = Mathf.RoundToInt(pixelWidth);
        int width = Math.Max(MinimumViewportDimension, roundedWidth);
        float pixelHeight = logicalSize.Y * pixels;
        int roundedHeight = Mathf.RoundToInt(pixelHeight);
        int height = Math.Max(MinimumViewportDimension, roundedHeight);
        _viewport.Size = new(width, height);
    }

    internal void SetEditorPhysics(bool enabled)
    {
        _editorPhysics = enabled;
        if (_model is null)
        {
            return;
        }

        foreach (var node in _model.GetChildren())
        {
            if (node is CharacterPhysics or CharacterChestPhysics)
            {
                node.ProcessMode = enabled ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
            }
        }
    }

    internal void SetEditorPose(int? clip)
    {
        _editorPoseClip = clip is { } selected && EditorPoses.Any(
            pose => pose.Clip == selected) ? selected : null;
        int target = _editorPoseClip ?? _initialEditorClip;
        _editorAnimation?.SelectClip(target);
        float mouth = _editorFace.MouthOpenness(_editorFaceClock);
        _animateFace?.Invoke(_editorEyeOpenness, mouth, 0);
    }

    internal void SetEditorBreathing(bool enabled)
    {
        _editorBreathing = enabled;
        _editorAnimation?.SetBreathing(enabled);
    }

    internal void SetEditorLookAtCamera(bool enabled)
    {
        _editorLookAtCamera = enabled;
        _setEditorLookAtCamera?.Invoke(enabled);
    }

    internal void SetEditorAnimationPaused(bool paused)
    {
        _editorAnimationPaused = paused;
        _editorAnimation?.SetPaused(paused);
    }

    internal void SetEditorFace(CharacterEditorFace selection)
    {
        int eyes = EditorFaceOptions.Eyes.Contains(selection.Eyes) ? selection.Eyes : 0;
        int mouth = EditorFaceOptions.Mouth.Contains(selection.Mouth) ? selection.Mouth : 0;
        int brow = EditorFaceOptions.Brows.Contains(selection.Brow) ? selection.Brow : 0;
        _editorFace = new(
            eyes,
            mouth,
            brow,
            selection.Animated);
        _editorFaceClock = 0;
        _editorEyeOpenness = CharacterFaceAnimation.OpennessCap;
        _setEditorFace?.Invoke(_editorFace);
        _editorAnimation?._PhysicsProcess(0);
        float mouthOpenness = _editorFace.MouthOpenness(_editorFaceClock);
        _animateFace?.Invoke(_editorEyeOpenness, mouthOpenness, 0);
    }

    internal void FrameHead()
    {
        _focus = new Vector3(0, HeadFocusHeight, 0);
        _yaw = _pitch = 0;
        _distance = HeadCameraDistance;
        UpdateCamera();
    }

    internal void RenderOnce()
    {
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    internal void ResumeRendering()
    {
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible;
    }

    internal Image Capture()
    {
        return _viewport.GetTexture().GetImage();
    }

    public override void _Ready()
    {
        AddChild(_viewport);
        if (FixedResolution)
        {
            _viewport.Size = RenderSize;
            _viewport.Msaa3D = (Viewport.Msaa)ProjectSettings.GetSetting(
                "rendering/anti_aliasing/quality/msaa_3d", (int)Viewport.Msaa.Msaa8X).AsInt32();
        }
        else
        {
            ViewportResolution.FitWindow(_viewport, RenderSize);
        }

        _viewport.AddChild(_camera);
        if (CameraCenterMarker is { } marker)
        {
            marker.Texture = LoadCameraCenter();
        }

        _viewport.AddChild(_lightingPass);
        Texture = _viewport.GetTexture();
        _unavailable.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_unavailable);
        _unavailable.Hide();
        Hide();
        SetProcess(false);
        if (GameSettings.Instance is { } settings)
        {
            settings.ValueChanged += ApplyDisplaySettings;
        }
    }

    public override void _ExitTree()
    {
        if (GameSettings.Instance is { } settings)
        {
            settings.ValueChanged -= ApplyDisplaySettings;
        }
    }

    private void ApplyDisplaySettings(string group, string key)
    {
        if (group == "system" && key == "show_shadows")
        {
            PrepareLighting(false);
        }
        if (group == "system" && key == "show_focus_point" && !GameSettings.Instance.GetValue(group, key).AsBool())
        {
            CameraCenterMarker?.Hide();
        }
    }

    internal void Display(
        CharacterCard selected,
        int useCase = 0,
        bool resetCamera = true,
        bool outdoorShoes = false,
        int? conversationClip = null,
        int? thumbnailKind = null,
        CharacterModel.EncounterOutfit? previewOutfit = null,
        bool preserveSkinLiquid = false)
    {
        if (resetCamera)
        {
            _conversationResetCamera = null;
            if (EditorInput)
            {
                _editorPoseClip = null;
                _editorFace = new();
                _editorFaceClock = 0;
                _editorEyeOpenness = CharacterFaceAnimation.OpennessCap;
            }
        }
        if (_model is not null)
        {
            _viewport.RemoveChild(_model);
            _model.QueueFree();
            _model = null;
        }
        _blinkMeshes = [];
        MeshParts = [];
        _wardrobeActions = null;
        _updatePalette = null;
        _updateAppearance = null;
        _changeUseCase = null;
        _updateShape = null;
        _changeConversationPose = null;
        _animateFace = null;
        _setGazeTarget = null;
        _editorAnimation = null;
        _setEditorLookAtCamera = null;
        _setEditorFace = null;
        EditorPoses = [];
        EditorFaceOptions = new([], [], []);
        _nativeBlink = new();
        SetConversationVoice(null);
        _conversation = conversationClip.HasValue;
        _dirtyOutfitParts = 0;
        SetProcess(false);
        _unavailable.Hide();
        CameraCenterMarker?.Hide();
        try
        {
            var lighting = PrepareLighting(resetCamera);
            if (thumbnailKind is { } kind)
            {
                _model = CharacterModel.BuildThumbnail(selected, kind, lighting);
            }
            else
            {
                global::CharacterCard computedSelected = selected;
                int computedUseCase = useCase;
                bool computedOutdoorShoes = outdoorShoes;
                bool computedEditingPose = !resetCamera;
                int? computedConversationClip = conversationClip;
                global::System.Action<global::System.Action<float, float, double>>? computedBindFaceAnimation = animate => _animateFace = animate;
                global::System.Action<global::System.Action<global::System.Func<int, global::Godot.Vector3?>?>>? computedBindGazeTarget = setter => _setGazeTarget = setter;
                global::CharacterLightingBinding? computedLighting = lighting;
                global::System.Action<global::System.Action<byte[]>>? computedBindPalette = update => _updatePalette = update;
                global::CharacterModel.EncounterOutfit? computedPreviewOutfit = previewOutfit;
                global::System.Action<global::System.Action<byte[]>>? computedBindShape = EditorInput ? update => _updateShape = update : null;
                var built = CharacterModel.Build(
                    computedSelected,
                    computedUseCase,
                    computedOutdoorShoes,
                    editingPose: computedEditingPose,
                    computedConversationClip,
                    bindFaceAnimation: computedBindFaceAnimation,
                    bindGazeTarget: computedBindGazeTarget,
                    lighting: computedLighting,
                    bindPalette: computedBindPalette,
                    previewOutfit: computedPreviewOutfit,
                    bindShape: computedBindShape,
                    bindAppearance: EditorInput ? update => _updateAppearance = update : null,
                    preserveSkinLiquid: preserveSkinLiquid);
                _model = built.Model;
                MeshParts = built.MeshParts;
                _wardrobeActions = built.WardrobeActions;
                _changeConversationPose = built.ChangeConversationPose;
                _changeUseCase = built.ChangeUseCase;
                _editorAnimation = built.EditorAnimation;
                _setEditorLookAtCamera = built.SetEditorLookAtCamera;
                _initialEditorClip = built.InitialEditorClip;
                EditorPoses = built.EditorPoses;
                _setEditorFace = built.SetEditorFace;
                EditorFaceOptions = built.EditorFaceOptions;
            }
            _viewport.AddChild(_model);
            if (EditorInput)
            {
                SetEditorPose(_editorPoseClip);
                SetEditorBreathing(_editorBreathing);
                SetEditorLookAtCamera(_editorLookAtCamera);
                SetEditorAnimationPaused(_editorAnimationPaused);
                SetEditorPhysics(_editorPhysics);
                _setEditorFace?.Invoke(_editorFace);
                float mouth = _editorFace.MouthOpenness(_editorFaceClock);
                _animateFace?.Invoke(_editorEyeOpenness, mouth, 0);
            }
            _blinkMeshes = _model.GetChildren()
                .OfType<MeshInstance3D>()
                .Where(
                    mesh => mesh.GetBlendShapeCount() > 0)
                .ToArray();
            if (resetCamera)
            {
                _blinkClock = -InitialBlinkDelay;
            }

            bool computedEnable = EditorInput || _conversation || _blinkMeshes.Length > 0 || _wardrobeActions is not null;
            SetProcess(computedEnable);
            if (resetCamera)
            {
                ResetCamera();
            }

            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible;
            MouseFilter = _conversation ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
            Texture = _viewport.GetTexture();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
        {
            string computedMessage = $"Could not preview '{selected.Member.CardFilename}'. {error.Message}";
            GD.PushWarning(computedMessage);
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            MouseFilter = MouseFilterEnum.Ignore;
            Texture = null;
            _unavailable.Show();
        }
        Show();
    }

    internal void FrameCatalogThumbnail(int kind = (int)CatalogFrame.Bounds)
    {
        if (_model is not null && CatalogFraming(_model, kind) is { } framing)
        {
            _focus = framing.Focus;
            _distance = framing.Distance;
            _yaw = _pitch = 0;
            UpdateCamera();
        }
    }

    internal readonly record struct CatalogCameraFrame(Vector3 Focus, float Distance);

    internal static Camera3D CreateCatalogCamera(Node3D model, int kind)
    {
        var framing = CatalogFraming(model, kind)!.Value;
        var position = framing.Focus + Vector3.Back * framing.Distance;

        return new Camera3D
        {
            Fov = Mathf.RadToDeg(NativeVerticalFov),
            Near = CameraNearPlane,
            Far = CameraFarPlane,
            Transform = new Transform3D(Basis.Identity, position)
        };
    }

    private static CatalogCameraFrame? CatalogFraming(Node3D model, int kind)
    {
        var frame = (CatalogFrame)kind;
        if (frame == CatalogFrame.Creator)
        {
            var creatorFocus = new Vector3(0, CreatorFocusHeight, 0);

            return new CatalogCameraFrame(creatorFocus, CreatorCameraDistance);
        }
        var meshes = model.GetChildren().OfType<MeshInstance3D>().ToArray();
        if (meshes.Length == 0)
        {
            return null;
        }

        if (frame is CatalogFrame.Eyes or CatalogFrame.Brows)
        {
            var details = meshes.Where(
                mesh => frame == CatalogFrame.Brows
                ? mesh.Name.ToString().Contains("_mayu", StringComparison.Ordinal)
                : mesh.Name.ToString().Contains("_meL", StringComparison.Ordinal) || mesh.Name.ToString().Contains("_meR", StringComparison.Ordinal)).ToArray();
            if (details.Length > 0)
            {
                meshes = details;
            }
        }
        var bounds = meshes[0].GetAabb();
        foreach (var mesh in meshes.Skip(1))
        {
            var meshBounds = mesh.GetAabb();
            bounds = bounds.Merge(meshBounds);
        }

        var focus = bounds.GetCenter();
        float distance = Mathf.Max(bounds.Size.X, bounds.Size.Y) * ThumbnailFrameScale / Mathf.Tan(NativeVerticalFov * 0.5f) + bounds.Size.Z * 0.5f;

        return new CatalogCameraFrame(focus, distance);
    }

    internal void FreezeAnimation()
    {
        SetProcess(false);
        if (_model is not null)
        {
            _model.ProcessMode = ProcessModeEnum.Disabled;
        }
    }
    private Action<byte[]>? _updateShape;

    internal void UpdateShape(byte[] fields)
    {
        _updateShape?.Invoke(fields);
        RefreshEditorMeshes();
    }

    internal void UpdateAppearance(CharacterAppearanceSettings? appearance)
    {
        _updateAppearance?.Invoke(appearance);
    }

    internal bool TryChangeUseCase(int useCase)
    {
        if (_changeUseCase?.Invoke(useCase) != true)
        {
            return false;
        }
        RefreshEditorMeshes();

        return true;
    }

    private void RefreshEditorMeshes()
    {
        if (_model is null)
        {
            return;
        }

        _blinkMeshes = _model.GetChildren()
            .OfType<MeshInstance3D>()
            .Where(
                mesh => mesh.GetBlendShapeCount() > 0)
            .ToArray();
        CharacterLighting.ForModel(_model)?.Refresh();
        foreach (var shadows in _model.GetChildren().OfType<CharacterShadows>())
        {
            shadows.RefreshMeshes();
        }
        if (EditorInput)
        {
            SetEditorPhysics(_editorPhysics);
        }
    }

    internal void UpdatePalette(byte[] fields)
    {
        _updatePalette?.Invoke(fields);
    }

    internal void OutfitPartChanged(int part)
    {
        _dirtyOutfitParts |= 1u << part;
    }

    internal void ChangeLegwear(bool outdoorShoes)
    {
        _wardrobeActions?.UpdateLegs(outdoorShoes);
        RefreshEditorMeshes();
    }

    internal void ChangeSkirtLength()
    {
        _wardrobeActions?.UpdateSkirt();
    }

    internal void ChangeWardrobePose(bool underwear = false)
    {
        _wardrobeActions?.UpdatePose?.Invoke(underwear);
    }

    internal void SetConversationPose(int clip, CharacterFaceExpression? face)
    {
        _changeConversationPose?.Invoke(clip, face);
        // Expression variants replace face meshes and their materials.
        if (_model is not null)
        {
            CharacterLighting.ForModel(_model)?.Refresh();
        }
    }

    internal void SetConversationCamera(int mode, int speakerHeight, int listenerHeight)
    {
        if (!_conversation || (uint)mode >= CharacterConversationCamera.PresetCount || (uint)speakerHeight >= CharacterConversationCamera.HeightCount || (uint)listenerHeight >= CharacterConversationCamera.HeightCount)
        {
            return;
        }

        var table = Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_02.lst") ??
            Assets.Instance.ReadRegisteredMember("jg2p00_", "jg2_00_00_02.lst");
        if (table is null)
        {
            return;
        }

        if (CharacterConversationCamera.Filename(
            table,
            mode,
            speakerHeight,
            listenerHeight) is not { } name)
        {
            return;
        }

        var bytes = Assets.Instance.ReadMember("jg2p01_00_00", name) ??
            Assets.Instance.ReadRegisteredMember("jg2p01_", name);
        if (bytes is null || CharacterConversationCamera.Read(bytes) is not { } native ||
            native.Fov <= 0 || native.Fov >= Mathf.Pi)
        {
            return;
        }
        // 5B41E0: native row-vector Tz * RyRxRz * anchor. The conversation
        // camera's anchor starts as identity (4F2B80); these offsets are ICF data.
        var angles = new Vector3(native.Pitch, native.Yaw, native.Roll);
        var target = new Vector3(native.AnchorX, native.AnchorY, native.AnchorZ);
        float fov = Mathf.RadToDeg(native.Fov);
        var pose = new GameCameraPose(
            angles,
            target,
            native.Distance,
            fov);
        _conversationResetCamera = pose;
        ApplyShortcutCamera(pose);
    }

    internal void SetConversationVoice(AudioStreamPlayer? voice)
    {
        _voice = voice;
        _voiceMouth = voice?.Stream is { } stream ? new VoiceMouth(stream) : null;
    }

    internal void PlaceConversationModel(float x, float yawDegrees)
    {
        if (_model is not { } model)
        {
            return;
        }

        model.Position = new(x, 0, 0);
        model.RotationDegrees = new(0, yawDegrees, 0);
    }

    internal void SetConversationPartner(CharacterPreview? other)
    {
        var setter = _setGazeTarget;
        if (setter is not null)
        {
            Func<int, Vector3?>? target = other is null ? null : other.ConversationTarget;
            setter.Invoke(
                target);
        }
    }

    private Vector3? ConversationTarget(int frame)
    {
        if (_model is not { } model || !GodotObject.IsInstanceValid(model))
        {
            return null;
        }

        string name = frame == EyeTargetFrame ? "AS00_N_megane" : "a01_J_Kokan_010";
        foreach (var rig in model.GetChildren().OfType<Skeleton3D>())
        {
            if (rig.FindBone(name) is var bone && bone >= 0)
            {
                global::Godot.Node3D receiverModel = model;
                global::Godot.Vector3 computedLocalPoint = rig.GetBoneGlobalPose(bone).Origin;

                return receiverModel.ToGlobal(computedLocalPoint);
            }
        }

        return null;
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
        {
            return;
        }
        // Apply only the latest value for each edited part on this frame.
        while (_dirtyOutfitParts != 0)
        {
            int part = System.Numerics.BitOperations.TrailingZeroCount(_dirtyOutfitParts);
            _dirtyOutfitParts &= ~(1u << part);
            _wardrobeActions?.UpdateMaterial(part);
        }
        if (_conversation)
        {
            float mouth = 0;
            if (_voice is { } voice && GodotObject.IsInstanceValid(voice))
            {
                var voiceMouth = _voiceMouth;
                if (voiceMouth is not null)
                {
                    double playbackPosition = voice.GetPlaybackPosition();
                    mouth = voiceMouth.Sample(playbackPosition, voice.Playing);
                }
            }
            var animateFace = _animateFace;
            if (animateFace is not null)
            {
                float eyes = _nativeBlink.Update(delta);
                animateFace.Invoke(eyes, mouth, delta);
            }

            return;
        }
        if (EditorInput)
        {
            if (_editorAnimationPaused)
            {
                return;
            }
            bool nativeBlink = _editorFace.Animated || _editorFace is { Eyes: 0, Mouth: 0, Brow: 0 };
            _editorEyeOpenness = nativeBlink ? _nativeBlink.Update(delta) : CharacterFaceAnimation.OpennessCap;
            _editorFaceClock += Math.Max(0, delta);
            float mouth = _editorFace.MouthOpenness(_editorFaceClock);
            _animateFace?.Invoke(_editorEyeOpenness, mouth, delta);

            return;
        }
        _blinkClock += (float)delta;
        float rawClosure = _blinkClock < BlinkClosingSeconds
            ? _blinkClock / BlinkClosingSeconds
            : (BlinkTotalSeconds - _blinkClock) / BlinkOpeningSeconds;
        float closure = Mathf.Clamp(rawClosure, 0, 1);
        foreach (var mesh in _blinkMeshes)
        {
            if (mesh.GetBlendShapeCount() > 0)
            {
                mesh.SetBlendShapeValue(0, closure);
            }
        }
        if (_blinkClock >= BlinkTotalSeconds)
        {
            _blinkClock = -(MinimumBlinkPauseSeconds + BlinkPauseRangeSeconds * Random.Shared.NextSingle());
        }
    }

    public override bool _HasPoint(Vector2 point)
    {
        return (CameraInputArea ?? new Rect2(Vector2.Zero, Size)).HasPoint(point);
    }

    internal bool HandlesCameraButton(InputEvent input)
    {
        return _model is not null && IsVisibleInTree() &&
        MakeInputLocal(input) is InputEventMouseButton mouse && _HasPoint(mouse.Position);
    }

    public override void _Input(InputEvent input)
    {
        if (EditorInput || _conversation || input is not InputEventKey key || !HandleViewShortcut(key))
        {
            return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _GuiInput(InputEvent input)
    {
        if (_model is null)
        {
            return;
        }

        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            float wheelDistance = _distance + (wheel.ButtonIndex == MouseButton.WheelUp ? -CameraWheelStep : CameraWheelStep);
            _distance = Mathf.Clamp(wheelDistance, MinimumCameraDistance, MaximumCameraDistance);
            UpdateCamera();
            AcceptEvent();

            return;
        }
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button)
        {
            if (CameraCenterMarker is { } marker)
            {
                bool dragging = button.Pressed || (button.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0;
                bool showFocus = GameSettings.Instance?.GetValue("system", "show_focus_point").AsBool() ?? true;
                marker.Visible = dragging && showFocus;
            }

            return;
        }
        if (input is not InputEventMouseMotion motion)
        {
            return;
        }

        var buttons = motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right);
        if (CameraCenterMarker is { } center)
        {
            bool showFocus = GameSettings.Instance?.GetValue("system", "show_focus_point").AsBool() ?? true;
            center.Visible = buttons != 0 && showFocus;
        }

        var delta = motion.Relative;
        switch (buttons)
        {
            case MouseButtonMask.Left:
                _yaw = (_yaw + delta.X * CameraYawSensitivity) % Mathf.Tau;
                _pitch = (_pitch + delta.Y * CameraPitchSensitivity) % Mathf.Tau;
                break;
            case MouseButtonMask.Right:
                TranslateCamera(delta);
                break;
            case MouseButtonMask.Left | MouseButtonMask.Right:
                TranslateFocus(delta);
                break;
            case 0:
                return;
            default:
                return;
        }
        UpdateCamera();
        AcceptEvent();
    }

    internal void ResetCamera()
    {
        if (_conversation && _conversationResetCamera is { } pose)
        {
            ApplyShortcutCamera(pose);

            return;
        }

        _camera.Fov = Mathf.RadToDeg(NativeVerticalFov);
        CameraCenterMarker?.Hide();
        float focusHeight = _conversation ? ConversationFocusHeight : DefaultFocusHeight;
        _focus = new Vector3(0, focusHeight, 0);
        _yaw = _pitch = 0;
        _roll = 0;
        _distance = _conversation ? ConversationCameraDistance : DefaultCameraDistance;
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        var angles = new Vector3(_pitch, _yaw, _roll);
        var orbit = Basis.FromEuler(angles);
        var cameraPosition = _focus + orbit.Z * _distance;
        _camera.Transform = new Transform3D(orbit, cameraPosition);
        if (CameraCenterMarker is { } marker)
        {
            // The native marker is a two-unit billboard at the center of projection.
            float halfFov = Mathf.DegToRad(_camera.Fov) * 0.5f;
            float diameter = Size.Y / (Mathf.Tan(halfFov) * _distance);
            marker.Size = new Vector2(diameter, diameter);
            marker.Position = Position + (Size - marker.Size) * 0.5f;
        }
    }

    private void TranslateFocus(Vector2 delta)
    {
        var angles = new Vector3(0, _yaw, 0);
        var horizontal = Basis.FromEuler(angles) * new Vector3(delta.X, 0, delta.Y) * CameraTranslationSensitivity;
        float groundX = _focus.X + horizontal.X;
        float groundY = _focus.Z + horizontal.Z;
        var ground = new Vector2(groundX, groundY).LimitLength(MaximumFocusRadius);
        _focus.X = ground.X;
        _focus.Z = ground.Y;
    }

    private void TranslateCamera(Vector2 delta)
    {
        float distance = _distance + delta.X * CameraTranslationSensitivity;
        _distance = Mathf.Clamp(distance, MinimumCameraDistance, MaximumCameraDistance);
        float height = _focus.Y - delta.Y * CameraTranslationSensitivity;
        _focus.Y = Mathf.Clamp(height, 0, MaximumFocusHeight);
    }

    internal static Texture2D? LoadCameraCenter()
    {
        try
        {
            if (Assets.Instance.ReadMember("base", "centerXX.xx") is not { } bytes ||
                !Assets.Instance.ReadModel(bytes).Textures.TryGetValue("Target.tga", out var target))
            {
                return null;
            }

            using var image = new Image();

            return image.LoadTgaFromBuffer(target) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            string computedMessage2 = $"Could not load the wardrobe camera marker. {error.Message}";
            GD.PushWarning(computedMessage2);

            return null;
        }
    }
}
