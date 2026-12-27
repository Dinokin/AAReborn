using System.Numerics;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Rendering;
using AAReborn.Settings;
using Godot;
using Environment = Godot.Environment;
using Vector2 = Godot.Vector2;
using Vector3 = Godot.Vector3;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview : TextureRect
{
    internal const float NativeVerticalFovRadians = 0.4f;
    private const int PreviewViewportWidth = 629;
    private const int PreviewViewportHeight = 584;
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
    private const float InitialBlinkDelay = 0.85f;
    private const int EyeTargetFrame = 19;
    private const string EyeTargetBone = "AS00_N_megane";
    private const string PelvisTargetBone = "a01_J_Kokan_010";
    private const float ConversationFocusHeight = 17;
    private const float DefaultFocusHeight = 11;
    private const float ConversationCameraDistance = 29;
    private const float DefaultCameraDistance = 60;

    private const int RestingConversationClip = -1;
    private static readonly Vector2 CameraOrbitSensitivity = new(0.01f, 0.05f);
    private static readonly string[] TorsoBones = ["a01_J_Neck_01", "a01_J_ArmL_01", "a01_J_ArmR_01", "a01_J_Kosi_020"];
    private static readonly string[] KneeBones = ["a01_J_LegL_01", "a01_J_LegR_01"];
    private static readonly string[] LowerBodyBones = ["a01_J_Hip_010", "a01_J_UplegL_010", "a01_J_UplegR_010", .. KneeBones];
    private static readonly string[] LegBones = [.. KneeBones, "a01_J_FootL_03", "a01_J_FootR_03", "a01_J_ToesL_01", "a01_J_ToesR_01"];
    private static readonly string[] FullBodyBones = [.. TorsoBones, .. LegBones, "a01_J_UdeL_01", "a01_J_UdeR_01", "a01_J_NakaL_03", "a01_J_NakaR_03"];
    private readonly Camera3D _camera;
    private readonly CameraTouchGestures _cameraTouch = new();
    private readonly CharacterPreview? _conversationView;
    private readonly Environment _displayEnvironment;
    private readonly DirectionalLight3D _lightingPass;

    private readonly Label _unavailable = new()
    {
        Text = "3D preview unavailable",
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly SubViewport _viewport;
    private Action<float, float, double>? _animateFace;
    private TextureRect? _backdrop;
    private float _blinkClock;
    private ulong[] _blinkMeshes = [];
    private Action<int, CharacterFaceExpression?>? _changeConversationPose;
    private Func<int, bool>? _changeUseCase;
    private bool _conversation;
    private CharacterFaceExpression? _conversationFace;
    private CharacterPhysics? _conversationPhysics;
    private ConversationWardrobe? _conversationWardrobe;
    private Sprite3D? _creatorPivot;

    private HashSet<string>? _creatorTextureNames;
    private Vector2 _cursorDragOrigin;
    private uint _dirtyOutfitParts;
    private float _distance;
    private CharacterConversationAnimation? _editorAnimation;
    private Rect2 _editorArea;
    private float _editorEyeOpenness = CharacterFaceAnimation.OpennessCap;
    private MeshInstance3D? _encodedBackdrop;
    private GazeBone? _eyeGazeTarget;
    private Vector3 _focus;
    private OutfitView? _framedView;
    private Node3D? _gazeTargetModel;
    private List<GazeRigVersion>? _gazeTargetRigs;
    private bool _gazeTargetsDirty;
    private Node3D? _model;
    private Input.MouseModeEnum? _mouseModeBeforeDrag;
    private NativeBlink _nativeBlink = new();
    private OpeningModel? _opening;
    private CampusAssetWorker? _openingWorker;
    private GazeBone? _pelvisGazeTarget;
    private float _pitch;

    private IReadOnlyList<CreatorModelTargets> _ruleTargets = [];
    private CharacterPreview? _secondParticipant;
    private Action<Func<int, Vector3?>?>? _setGazeTarget;
    private Action<AauSliderValue[]>? _updateAauSliders;
    private Action<RosterMember>? _updateEyeTextures;
    private Action<byte[], AauTanEdits>? _updatePalette;
    private Func<byte[], RosterMember, bool>? _updateShape;
    private AudioStreamPlayer? _voice;
    private VoiceMouth? _voiceMouth;
    private CharacterModel.WardrobeActions? _wardrobeActions;
    private float _yaw;

    public CharacterPreview()
    {
        _viewport = new SubViewport
        {
            Name = "ModelViewport",
            Size = new Vector2I(PreviewViewportWidth, PreviewViewportHeight),
            OwnWorld3D = true,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };

        _camera = new Camera3D
        {
            Name = "ModelCamera",
            Fov = Mathf.RadToDeg(NativeVerticalFovRadians),
            Near = CameraNearPlane,
            Far = CameraFarPlane,
            Current = true
        };

        _displayEnvironment = CharacterDrawOrder.CreateDisplayEnvironment();
        _lightingPass = CharacterShadows.CreateLight();
    }

    internal CharacterPreview(CharacterPreview conversationView)
    {
        _conversationView = conversationView;
        _viewport = conversationView._viewport;
        _camera = conversationView._camera;
        _displayEnvironment = conversationView._displayEnvironment;
        _lightingPass = conversationView._lightingPass;
    }

    internal int EditorPoseNumber { get; private set; }
    internal int LastEditorPoseNumber { get; private set; }
    internal IEnumerable<string> CreatorTextureNames => _creatorTextureNames ?? Enumerable.Empty<string>();

    internal Vector2I RenderSize { get; init; } = new(PreviewViewportWidth, PreviewViewportHeight);

    internal bool FixedResolution { get; init; }

    internal Rect2? CameraInputArea { get; init; }

    internal Action? FinishCreatorEdit { get; private set; }

    internal bool EditorInput { get; init; }

    internal bool WardrobeEditor { get; init; }
    internal AauMemberAppearance? WardrobeStyle { get; set; }

    internal bool PreviewAvailable => _model is not null && !_unavailable.Visible;

    private bool ShowsActor => IsVisibleInTree() && PreviewAvailable;
    internal bool HasVisibleModel => ShowsActor || _secondParticipant?.ShowsActor == true;
    internal Action<string?>? UpdateHairHighlight { get; private set; }

    internal CharacterModel.PreparedEncounterModels? PartnerModels { get; private set; }

    internal NativeCharacter.WindTarget ConversationWindTarget => _conversationPhysics is not null && IsVisibleInTree() ? _conversationPhysics.WindTarget : default;

    internal bool PendingOpeningFit => _conversationPhysics?.Cloth is { AwaitingPose: true };

    internal bool SettlingOpeningFit => _conversationPhysics?.Cloth?.Runtime?.WarmingGarment == true;

    internal IReadOnlyList<CreatorModelTargets> ModelRuleTargets() => _ruleTargets;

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

    internal int AdjacentEditorPose(bool next)
    {
        if (_editorAnimation is null)
            return EditorPoseNumber;

        int step = next ? 1 : -1;

        for (int clip = EditorPoseNumber + step; (uint)clip <= (uint)LastEditorPoseNumber; clip += step)
        {
            // Slot zero is the reference pose. Other frame-zero slots are padding.
            if (clip == 0 || _editorAnimation.PhotoFrameRange(clip) != Vector2.Zero)
                return clip;
        }

        return EditorPoseNumber;
    }

    internal void ApplyEditorPose(int number, bool restorePhotoPose, float? frame = null)
    {
        if (_editorAnimation is null || (uint)number > (uint)LastEditorPoseNumber)
            return;

        EditorPoseNumber = number;
        _editorAnimation.SelectClip(number, restorePhotoPose, frame);
        ReframeOutfit();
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

    internal void SetOpeningSimulation(bool enabled)
    {
        _conversationPhysics!.Hair.Body.SetProcess(enabled);
        _model!.GetNodeOrNull<CharacterConversationAnimation>("ConversationAnimation")?.SetProcess(enabled);
    }

    internal void SettleOpeningFit()
    {
        CharacterPhysics physics = _conversationPhysics!;
        JoltGarment cloth = physics.Cloth!;
        cloth.Prepare();
        cloth.Runtime?.Simulate(physics.Hair.Body, 0, true);
    }

    internal void RenderConversationOpening()
    {
        // Shared previews normally hide both models when their dialogue layer is hidden.
        if (_secondParticipant is { } second)
        {
            _model?.Show();
            second._model?.Show();
        }

        RenderOnce();
    }

    internal void RenderOnce()
    {
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    internal void SetBackdrop(Texture2D? texture, Material? material)
    {
        if (_backdrop is null)
        {
            const int backdropLayer = -1;

            var canvas = new CanvasLayer
            {
                Layer = backdropLayer
            };

            _viewport.AddChild(canvas);

            _backdrop = new TextureRect
            {
                ExpandMode = ExpandModeEnum.IgnoreSize,
                StretchMode = StretchModeEnum.KeepAspectCovered,
                MouseFilter = MouseFilterEnum.Ignore
            };

            canvas.AddChild(_backdrop);
            _displayEnvironment.BackgroundCanvasMaxLayer = backdropLayer;
            _encodedBackdrop = CharacterDrawOrder.EncodeBackdrop(_camera);
        }

        _viewport.TransparentBg = texture is null;
        _displayEnvironment.BackgroundMode = texture is null ? Environment.BGMode.ClearColor : Environment.BGMode.Canvas;
        _encodedBackdrop!.Visible = _backdrop.Visible = texture is not null;
        _backdrop.Material = material;
        _backdrop.TextureFilter = material is null ? TextureFilterEnum.ParentNode : TextureFilterEnum.LinearWithMipmaps;
        _backdrop.Texture = texture;
        _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    internal Image Capture() => _viewport.GetTexture().GetImage();

    internal static ShaderMaterial CreateCompositeMaterial() => new()
    {
        Shader = GD.Load<Shader>("res://game/shaders/characters/character_preview_composite.gdshader")
    };

    public override void _Ready()
    {
        VisibilityChanged += _cameraTouch.Reset;

        if (EditorInput)
        {
            VisibilityChanged += EndCursorCapture;
            MouseExited += ClearEditorHover;
            GetWindow().FocusExited += ClearEditorHover;
        }

        if (_conversationView != null)
        {
            _conversationView._secondParticipant = this;
            _camera.AddToGroup(CharacterShadows.SharedShadowCameraGroup);
            Material = _conversationView.Material;
        }
        else
        {
            InitializeViewport();

            if (GameSettings.Instance is { } settings)
                settings.ValueChanged += ApplyDisplaySettings;
        }

        _unavailable.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_unavailable);
        _unavailable.Hide();
        Hide();
        VisibilityChanged += UpdateConversationViewport;
        SetProcess(false);
    }

    private void InitializeViewport()
    {
        AddChild(_viewport);

        if (FixedResolution)
        {
            _viewport.Size = RenderSize;
            _viewport.Msaa3D = (Viewport.Msaa)ProjectSettings.GetSetting("rendering/anti_aliasing/quality/msaa_3d", (int)Viewport.Msaa.Msaa8X).AsInt32();
        }
        else
        {
            ViewportResolution.FitWindow(_viewport, RenderSize, EditorInput ? null : this);
        }

        _viewport.AddChild(new WorldEnvironment
        {
            Environment = _displayEnvironment
        });

        _viewport.AddChild(_camera);

        _viewport.AddChild(new CharacterDrawOrder
        {
            DirectionalShadowLight = _lightingPass,
            HasOtherLightReceivers = () => !_conversation
        });

        if ((EditorInput || WardrobeEditor) && LoadCameraCenter() is { } pivotTexture)
        {
            _creatorPivot = new Sprite3D
            {
                Name = "CameraCenter",
                Texture = pivotTexture,
                PixelSize = CreatorPivotDiameter / pivotTexture.GetWidth(),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                AlphaCut = SpriteBase3D.AlphaCutMode.OpaquePrepass,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false
            };

            _viewport.AddChild(_creatorPivot);
        }

        _viewport.AddChild(_lightingPass);
        Material = CreateCompositeMaterial();
        Texture = _viewport.GetTexture();
    }

    public override void _ExitTree()
    {
        _openingWorker?.Dispose();
        _openingWorker = null;
        _opening?.Dispose();
        _opening = null;

        if (EditorInput)
            GetWindow().FocusExited -= ClearEditorHover;

        FinishRuleDrag();
        EndCursorCapture();
        SetGazeTargetModel(null);

        if (_conversationView != null)
        {
            ClearModel();
            _conversationView.SetConversationPartner(null);
            _conversationView._secondParticipant = null;

            if (_conversationView.PreviewAvailable)
            {
                _conversationView._model!.Show();
                _conversationView.Texture = _viewport.GetTexture();
                _conversationView.UpdateConversationViewport();
            }
            else
            {
                _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            }
        }
        else if (GameSettings.Instance is { } settings)
        {
            settings.ValueChanged -= ApplyDisplaySettings;
        }
    }

    private void ApplyDisplaySettings(string group, string settingKey)
    {
        if (GameSettings.IsShadowSetting(group, settingKey))
            PrepareLighting(false);

        if (group == "system" && settingKey == "show_focus_point" && !GameSettings.Instance.GetValue(group, settingKey).AsBool())
            SetCameraMarkerVisible(false);
    }

    private void UpdateConversationViewport()
    {
        if (_conversationView != null)
        {
            _conversationView.UpdateConversationViewport();

            return;
        }

        if (_secondParticipant is { } second)
        {
            bool showFirst = ShowsActor;
            bool showSecond = second.ShowsActor;

            if (_model is { } model)
                model.Visible = showFirst;

            if (second._model is { } secondModel)
                secondModel.Visible = showSecond;

            // Either speaker can remain on screen alone. Composite their common viewport exactly once.
            Texture = showFirst ? _viewport.GetTexture() : null;
            second.Texture = !showFirst && showSecond ? _viewport.GetTexture() : null;
            _viewport.RenderTargetUpdateMode = showFirst || showSecond ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.Disabled;

            return;
        }

        // The dialogue can be drawn before the parent has ever sampled the close-up texture.
        if (_conversation && PreviewAvailable)
            _viewport.RenderTargetUpdateMode = IsVisibleInTree() ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.WhenVisible;
    }

    internal void AcceptOpening(OpeningModel opening)
    {
        if (opening.Profile == LightingProfile)
            _opening = opening;
        else
            opening.Dispose();
    }

    internal bool PreparingOpening(RosterMember member, CharacterAppearanceState appearance, CampusFootwearMode footwear, CharacterModel.PreparedEncounterModels sources)
    {
        if (_opening is not null)
            return false;

        if (_openingWorker is null)
        {
            var request = new OpeningModel(member, appearance, footwear, LightingProfile!.Value);

            CharacterModel.PreparedEncounterModels snapshot = sources.SnapshotCampus();
            _openingWorker = new CampusAssetWorker(Assets.Instance);
            _openingWorker.TryPrepare(() => request.Build(snapshot), prepared => _opening = prepared);
        }

        _openingWorker.InstallPrepared();

        if (_openingWorker.Busy)
            return true;

        _openingWorker.Dispose();
        _openingWorker = null;

        return false;
    }

    internal void Display(RosterMember selected, int useCase = 0, bool resetCamera = true, bool outdoorShoes = false, int? conversationClip = null, CharacterModel.EncounterOutfit? previewOutfit = null, CharacterModel.ConversationLiquid? conversationLiquid = null, CharacterModel.ConversationClothing? conversationClothing = null, CharacterModel.PreparedEncounterModels? preparedModels = null)
    {
        using var assetContext = new Assets.CharacterAssetContext(selected);
        int editorPoseNumber = EditorInput && !resetCamera ? EditorPoseNumber : 0;
        bool resetView = resetCamera && (_conversationView ?? _secondParticipant)?.PreviewAvailable != true;

        if (resetView)
        {
            (_conversationView ?? this)._conversationResetCamera = null;

            if (EditorInput)
                _editorEyeOpenness = CharacterFaceAnimation.OpennessCap;
        }

        ClearModel();
        _conversation = conversationClip.HasValue;
        _dirtyOutfitParts = 0;
        SetProcess(false);
        _unavailable.Hide();
        SetCameraMarkerVisible(false);

        try
        {
            OpeningModel? opening = _opening;
            _opening = null;

            if (opening is not null && (conversationClip != RestingConversationClip || conversationLiquid is not null || !opening.Matches(selected, useCase, conversationClothing)))
            {
                opening.Dispose();
                opening = null;
            }

            CharacterModel.WardrobePreviewMode wardrobeMode = WardrobeEditor
                ? CharacterModel.WardrobePreviewMode.Neutral
                : (EditorInput, resetCamera) switch
                {
                    (false, _) => CharacterModel.WardrobePreviewMode.ReadOnly,
                    (true, true) => CharacterModel.WardrobePreviewMode.Edit,
                    (true, false) => CharacterModel.WardrobePreviewMode.KeepEditPose
                };

            var presentation = new CharacterModel.ConversationPresentation(conversationClothing, conversationLiquid);

            if (WardrobeEditor)
                presentation = presentation with
                {
                    Appearance = new CharacterAppearanceState((WardrobeSlot)useCase, ClothingPreviewState.Dressed, WardrobeStyle)
                    {
                        UseStoredStyle = true
                    }
                };
            else if (_conversation && conversationClothing is { } clothing)
                presentation = presentation with
                {
                    Appearance = new CharacterAppearanceState((WardrobeSlot)useCase, clothing.State, selected.ActiveAauAppearance)
                    {
                        UseStoredStyle = true
                    }
                };

            CharacterModel.CreatorPreviewBinding? creatorPreview = EditorInput
                ? new CharacterModel.CreatorPreviewBinding(BindCreatorShape, editorPoseNumber, _creatorTextureNames ??= new HashSet<string>(StringComparer.Ordinal))
                {
                    BindPhotoFace = setter => _setPhotoFace = setter
                }
                : null;

            CharacterModel.BuildResult built;

            if (opening is not null)
            {
                _lighting = opening.Lighting;
                _loadedLightingProfile = opening.Profile;
                ApplyShadows(opening.ShadowTransform);
                built = opening.Built;
                _animateFace = opening.Face;
                _setGazeTarget = opening.Gaze;
                _updatePalette = opening.Palette;
                selected.Liquid.Attach(built.Model);
            }
            else
            {
                CharacterLightingBinding? lighting = _conversationView != null ? _conversationView.PrepareLighting(false) : PrepareLighting(resetCamera);
                built = CharacterModel.Build(selected, useCase, outdoorShoes, wardrobeMode, conversationClip, bindFaceAnimation: animate => _animateFace = animate, bindGazeTarget: setter => _setGazeTarget = setter, lighting: lighting, bindPalette: update => _updatePalette = update, previewOutfit: previewOutfit, creatorPreview: creatorPreview, conversation: presentation, preparedModels: preparedModels);
            }

            PartnerModels = built.Partner;

            if (_conversation && presentation.Appearance.HasValue)
                _conversationWardrobe = new ConversationWardrobe(selected, useCase, presentation);

            AttachModel(built);

            if (EditorInput)
            {
                if (PhotoPhysicsPaused)
                    SetModelPhysicsPaused(true);

                ApplyPhotoSettings();
                _editorAnimation?.RefreshPose();
                _animateFace?.Invoke(_editorEyeOpenness, 0, 0);
            }

            _blinkMeshes = OrdinaryBlinkMeshes(built.Model);

            if (resetCamera)
                _blinkClock = -InitialBlinkDelay;

            bool needsAnimationProcessing = EditorInput || _conversation || _blinkMeshes.Length > 0 || _wardrobeActions is not null;
            SetProcess(needsAnimationProcessing);

            if (resetView)
                (_conversationView ?? this).ResetCamera();
            else
                ReframeOutfit();

            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible;
            MouseFilter = _conversation ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
            Texture = _viewport.GetTexture();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
        {
            var previewFailureMessage = $"Could not preview '{selected.CardFilename}'. {error.Message}";
            Assets.Log?.Warn(previewFailureMessage);
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            MouseFilter = MouseFilterEnum.Ignore;
            Texture = null;
            _unavailable.Show();
        }

        Show();
        UpdateConversationViewport();
    }

    private void BindCreatorShape(Func<byte[], RosterMember, bool> update, Action finish)
    {
        _updateShape = update;
        FinishCreatorEdit = finish;
    }

    private void AttachModel(CharacterModel.BuildResult built)
    {
        SetGazeTargetModel(null);
        _model = built.Model;
        _conversationPhysics = _conversation ? _model.GetNode<CharacterPhysics>("CharacterPhysics") : null;
        _ruleTargets = built.RuleTargets;
        _ruleOverrides = built.CreatorRuleOverrides;
        _wardrobeActions = built.WardrobeActions;
        _changeConversationPose = built.ChangeConversationPose;
        _changeUseCase = built.ChangeUseCase;
        _updateAauSliders = built.UpdateAauSliders;
        _updateEyeTextures = built.UpdateEyeTextures;
        UpdateHairHighlight = built.UpdateHairHighlight;
        _editorAnimation = built.EditorAnimation;
        EditorPoseNumber = _editorAnimation?.CurrentClip ?? 0;
        LastEditorPoseNumber = built.LastEditorPoseNumber;

        _viewport.AddChild(_model);

        if ((_conversationView ?? _secondParticipant) is { } otherActor)
            SetConversationPartner(otherActor);
    }

    private void ClearModel()
    {
        PartnerModels = null;

        if (_model is not null)
        {
            SetGazeTargetModel(null);
            _viewport.RemoveChild(_model);
            _model.QueueFree();
            _model = null;
            _conversationPhysics = null;
        }

        _blinkMeshes = [];
        _ruleTargets = [];
        _ruleOverrides = null;
        _creatorTextureNames?.Clear();
        _wardrobeActions = null;
        _updatePalette = null;
        _changeUseCase = null;
        _updateShape = null;
        FinishCreatorEdit = null;
        _updateAauSliders = null;
        _updateEyeTextures = null;
        UpdateHairHighlight = null;
        _changeConversationPose = null;
        _conversationWardrobe = null;
        _conversationFace = null;
        _animateFace = null;
        _setPhotoFace = null;
        _setGazeTarget = null;
        _updateCardGaze = null;
        _editorAnimation = null;
        EditorPoseNumber = 0;
        LastEditorPoseNumber = 0;
        _nativeBlink = new NativeBlink();
        SetConversationVoice(null);
    }

    internal void FreezeAnimation()
    {
        SetProcess(false);

        if (_model is not null)
            _model.ProcessMode = ProcessModeEnum.Disabled;
    }

    internal void ApplyCreatorPreviewChanges(CreatorPreviewUpdate update)
    {
        if (update.Changes.EyeTextures)
            UpdateEyeTextures(update.Member);

        if (update.Changes.Palette)
            _updatePalette?.Invoke(update.AppearanceFields, update.Member.EditedTan);

        if (update.Changes.Shape && _updateShape?.Invoke(update.AppearanceFields, update.Member) == true)
        {
            RefreshEditorMeshes();
            ReframeOutfit();
        }
    }

    internal void UpdateAauSliders(AauSliderValue[] records)
    {
        _updateAauSliders?.Invoke(records);
        ReframeOutfit();
    }

    internal void UpdateEyeTextures(RosterMember member)
    {
        _updateEyeTextures?.Invoke(member);
    }

    internal bool TryChangeUseCase(int useCase)
    {
        if (_changeUseCase?.Invoke(useCase) != true)
            return false;

        RefreshEditorMeshes();

        return true;
    }

    private ulong[] OrdinaryBlinkMeshes(Node3D model)
    {
        return EditorInput || _conversation ? [] : model.GetChildren().OfType<MeshInstance3D>().Where(static mesh => mesh.GetBlendShapeCount() > 0).Select(static mesh => mesh.GetInstanceId()).ToArray();
    }

    private void RefreshEditorMeshes()
    {
        if (_model is null)
            return;

        _blinkMeshes = OrdinaryBlinkMeshes(_model);
        CharacterLighting.ForModel(_model)?.Refresh();

        _model.GetNodeOrNull<CharacterShadows>("CharacterShadows")?.RefreshMeshes();
    }

    internal void OutfitPartChanged(int part)
    {
        _dirtyOutfitParts |= 1u << part;
    }

    internal void ChangeLegwear(bool outdoorShoes)
    {
        if (_wardrobeActions?.UpdateLegs(outdoorShoes) == true)
            RefreshEditorMeshes();
    }

    internal void ChangeSkirtLength()
    {
        _wardrobeActions?.UpdateSkirt();
    }

    internal void ChangeWardrobePose(bool underwear = false)
    {
        _wardrobeActions?.UpdatePose?.Invoke(underwear);
        ReframeOutfit();
    }

    internal void SetConversationPose(int clip, CharacterFaceExpression? face)
    {
        if (!_conversation || _model is null)
            return;

        if (face.HasValue)
            _conversationFace = face;

        _changeConversationPose?.Invoke(clip, face);
    }

    internal void SampleConversationOpeningPose()
    {
        if (PreviewAvailable)
            _model!.GetNodeOrNull<CharacterConversationAnimation>("ConversationAnimation")?.RefreshPose();
    }

    internal static byte[]? ReadConversationCamera(int cameraPresetIndex, int speakerHeight, int listenerHeight)
    {
        if ((uint)cameraPresetIndex >= CharacterConversationCamera.PresetCount || (uint)speakerHeight >= CharacterConversationCamera.HeightCount || (uint)listenerHeight >= CharacterConversationCamera.HeightCount)
            return null;

        byte[]? table = Assets.Instance.ReadSharedMember("jg2p00_00_00", "jg2_00_00_02.lst", true) ?? Assets.Instance.ReadSharedRegisteredMember("jg2p00_", "jg2_00_00_02.lst");

        if (table is null || CharacterConversationCamera.Filename(table, cameraPresetIndex, speakerHeight, listenerHeight) is not { } name)
            return null;

        return Assets.Instance.ReadSharedMember("jg2p01_00_00", name, true) ?? Assets.Instance.ReadSharedRegisteredMember("jg2p01_", name);
    }

    internal void SetConversationCamera(byte[]? cameraBytes)
    {
        if (!_conversation || cameraBytes is null || CharacterConversationCamera.Read(cameraBytes) is not { } native || native.Fov <= 0 || native.Fov >= Mathf.Pi)
            return;

        // 5B41E0: native row-vector Tz * RyRxRz * anchor. The conversation
        // camera's anchor starts as identity (4F2B80); these offsets are ICF data.
        var angles = new Vector3(native.Pitch, native.Yaw, native.Roll);
        var anchorPosition = new Vector3(native.AnchorX, native.AnchorY, native.AnchorZ);
        float fov = Mathf.RadToDeg(native.Fov);
        var pose = new GameCameraPose(angles, anchorPosition, native.Distance, fov);
        _conversationResetCamera = pose;
        ApplyShortcutCamera(pose);
    }

    internal void SetConversationVoice(AudioStreamPlayer? voice, VoiceMouth? mouth = null)
    {
        _voice = voice;
        _voiceMouth = mouth;
        mouth?.Reset();
    }

    internal void PlaceConversationModel(float modelOffsetX, float yawDegrees)
    {
        if (_model is not { } model)
            return;

        CharacterPhysics physics = model.GetNode<CharacterPhysics>("CharacterPhysics");

        // Joint references must be created after moving the model into its conversation placement.
        physics.RebuildForPose(() =>
        {
            model.Position = new Vector3(modelOffsetX, 0, 0);
            model.RotationDegrees = new Vector3(0, yawDegrees, 0);
        });
    }

    internal void TurnConversationModel(float yawDegrees)
    {
        if (_model is not { } model)
            return;

        float modelOffsetX = model.Position.X;
        float yaw = model.RotationDegrees.Y + yawDegrees;
        PlaceConversationModel(modelOffsetX, yaw);
    }

    private void SetConversationPartner(CharacterPreview? partnerPreview)
    {
        _setGazeTarget?.Invoke(partnerPreview is null ? null : partnerPreview.ConversationTarget);
    }

    private Vector3? ConversationTarget(int frame)
    {
        if (_model is not { } model || !IsInstanceValid(model))
            return null;

        if (!ReferenceEquals(_gazeTargetModel, model))
            SetGazeTargetModel(model);
        else if (!_gazeTargetsDirty)
            foreach (GazeRigVersion rig in _gazeTargetRigs!)
            {
                if (rig.Rig.GetVersion() != rig.Version)
                {
                    _gazeTargetsDirty = true;

                    break;
                }
            }

        if (_gazeTargetsDirty)
            BindGazeTargets(model);

        GazeBone? target = frame == EyeTargetFrame ? _eyeGazeTarget : _pelvisGazeTarget;

        return target is { } bone ? model.ToGlobal(bone.Rig.GetBoneGlobalPose(bone.Index).Origin) : null;
    }

    private void SetGazeTargetModel(Node3D? model)
    {
        if (ReferenceEquals(_gazeTargetModel, model))
            return;

        if (_gazeTargetModel is { } previous && IsInstanceValid(previous))
            previous.ChildOrderChanged -= InvalidateGazeTargets;

        _gazeTargetModel = model;
        _gazeTargetRigs?.Clear();
        _eyeGazeTarget = null;
        _pelvisGazeTarget = null;
        _gazeTargetsDirty = true;

        if (model is not null)
            model.ChildOrderChanged += InvalidateGazeTargets;
    }

    private void InvalidateGazeTargets()
    {
        _gazeTargetsDirty = true;
    }

    private void BindGazeTargets(Node3D model)
    {
        List<GazeRigVersion> rigs = _gazeTargetRigs ??= [];
        rigs.Clear();
        _eyeGazeTarget = null;
        _pelvisGazeTarget = null;
        int childCount = model.GetChildCount();

        for (var child = 0; child < childCount; child++)
        {
            if (model.GetChild(child) is not CharacterSkeleton rig)
                continue;

            rigs.Add(new GazeRigVersion(rig, rig.GetVersion()));

            if (_eyeGazeTarget is null && rig.FindBone(EyeTargetBone) is var eye && eye >= 0)
                _eyeGazeTarget = new GazeBone(rig, eye);

            if (_pelvisGazeTarget is null && rig.FindBone(PelvisTargetBone) is var pelvis && pelvis >= 0)
                _pelvisGazeTarget = new GazeBone(rig, pelvis);

            if (_eyeGazeTarget is not null && _pelvisGazeTarget is not null)
                break;
        }

        _gazeTargetsDirty = false;
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
            return;

        // Apply only the latest value for each edited part on this frame.
        while (_dirtyOutfitParts != 0)
        {
            int part = BitOperations.TrailingZeroCount(_dirtyOutfitParts);
            _dirtyOutfitParts &= ~(1u << part);
            _wardrobeActions?.UpdateMaterial(part);
        }

        if (_conversation)
        {
            float mouth = 0;

            if (_voice is { } voice && IsInstanceValid(voice))
                mouth = _voiceMouth?.Sample(voice) ?? 0;

            Action<float, float, double>? animateFace = _animateFace;

            if (animateFace is not null)
            {
                float eyes = _nativeBlink.Update(delta);
                animateFace.Invoke(eyes, mouth, delta);
            }

            return;
        }

        if (EditorInput)
        {
            _editorEyeOpenness = _photoActive ? _photoEyes : _nativeBlink.Update(delta);
            _animateFace?.Invoke(_editorEyeOpenness, _photoActive ? _photoMouth : 0, delta);

            return;
        }

        NativeFace.PreviewBlink(ref _blinkClock, delta, _blinkMeshes);
    }

    public override bool _HasPoint(Vector2 point) => (CameraInputArea ?? new Rect2(Vector2.Zero, Size)).HasPoint(point);

    internal bool HandlesCameraButton(InputEvent inputEvent) => _model is not null && IsVisibleInTree() && MakeInputLocal(inputEvent) is InputEventMouseButton mouse && _HasPoint(mouse.Position);

    public override void _Input(InputEvent inputEvent)
    {
        if (_mouseModeBeforeDrag.HasValue && inputEvent is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left or MouseButton.Right } release && (release.ButtonMask & CameraDragButtons) == 0)
            EndCursorCapture();

        if (EditorInput || _conversation || inputEvent is not InputEventKey keyEvent || !HandleViewShortcut(keyEvent))
            return;

        GetViewport().SetInputAsHandled();
    }

    public override void _GuiInput(InputEvent inputEvent)
    {
        if (_model is null && _secondParticipant?.ShowsActor != true)
            return;

        if (EditorInput)
        {
            bool handled = PickPhotoBone(inputEvent) || HandleRuleGizmo(inputEvent);

            if (inputEvent is InputEventMouse mouse && mouse.Device != InputEvent.DeviceIdEmulation)
            {
                if (mouse.ButtonMask == 0 && !_mouseModeBeforeDrag.HasValue && _HasPoint(mouse.Position))
                    HoverEditorHandles(mouse.Position);
                else
                    ClearEditorHover();
            }
            else if (inputEvent is InputEventScreenTouch { Pressed: true })
            {
                ClearEditorHover();
            }

            if (handled)
            {
                AcceptEvent();

                return;
            }
        }

        if (!_conversation && HandleCameraTouch(inputEvent))
            return;

        if (inputEvent is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            int direction = wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
            float wheelDistance = EditorInput ? _distance * Mathf.Pow(CreatorWheelDistanceFactor, direction * (wheel.Factor > 0f ? wheel.Factor : 1f)) : _distance - direction * CameraWheelStep;
            _distance = Mathf.Clamp(wheelDistance, MinimumCameraDistance, MaximumCameraDistance);
            UpdateCamera();
            AcceptEvent();

            return;
        }

        if (inputEvent is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button)
        {
            bool dragging = button.Pressed || (button.ButtonMask & CameraDragButtons) != 0;

            if (EditorInput && button.Device != InputEvent.DeviceIdEmulation)
            {
                if (button.Pressed && !_mouseModeBeforeDrag.HasValue)
                {
                    _cursorDragOrigin = button.Position;
                    _mouseModeBeforeDrag = Input.MouseMode;
                    GetWindow().FocusExited += EndCursorCapture;
                    Input.MouseMode = Input.MouseModeEnum.Captured;
                }
                else if (!dragging)
                {
                    EndCursorCapture();
                }
            }

            SetCameraMarkerVisible(dragging);

            return;
        }

        if (inputEvent is not InputEventMouseMotion motion)
            return;

        MouseButtonMask buttons = motion.ButtonMask & CameraDragButtons;
        SetCameraMarkerVisible(buttons != 0);

        switch (buttons)
        {
            case MouseButtonMask.Left:
                OrbitCamera(EditorInput ? motion.ScreenRelative * CreatorOrbitRadiansPerPixel : motion.Relative * CameraOrbitSensitivity);

                break;
            case MouseButtonMask.Right:
                TranslateCamera(MouseTranslation(motion));

                break;
            case MouseButtonMask.Left | MouseButtonMask.Right:
                TranslateFocus(MouseTranslation(motion));

                break;
            case 0:
                return;
            default:
                return;
        }

        UpdateCamera();
        AcceptEvent();
    }

    private Vector2 MouseTranslation(InputEventMouseMotion motion)
    {
        if (!EditorInput)
            return motion.Relative * CameraTranslationSensitivity;

        // Project the drag onto the depth of the orbit pivot using the Creator's off-center frustum.
        float spanAtPivot = _camera.Size * _distance / _camera.Near;

        return motion.ScreenRelative * (spanAtPivot / _viewport.Size.Y);
    }

    private void EndCursorCapture()
    {
        if (_mouseModeBeforeDrag is not { } previousMode)
            return;

        _mouseModeBeforeDrag = null;
        Window window = GetWindow();
        window.FocusExited -= EndCursorCapture;
        Input.MouseMode = previousMode;

        if (window.HasFocus())
            WarpMouse(_cursorDragOrigin);

        SetCameraMarkerVisible(false);
    }

    private bool HandleCameraTouch(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && motion.Device == InputEvent.DeviceIdEmulation)
            return true;

        if (_cameraTouch.Handle(input) is not { } gesture)
            return false;

        SetCameraMarkerVisible(_cameraTouch.Active);

        if (gesture.Orbit != Vector2.Zero)
            OrbitCamera(gesture.Rotation);

        if (gesture.Pan != Vector2.Zero)
        {
            Vector3 offset = gesture.PanOffset(_camera, _distance, Size.Y);
            Vector2 ground = new Vector2(_focus.X + offset.X, _focus.Z + offset.Z).LimitLength(EditorInput ? CreatorPanRadius : MaximumFocusRadius);
            float height = _focus.Y + offset.Y;
            _focus = new Vector3(ground.X, EditorInput ? Mathf.Clamp(height, CreatorMinimumFocusHeight, CreatorMaximumFocusHeight) : Mathf.Clamp(height, 0, MaximumFocusHeight), ground.Y);
        }

        if (gesture.Scale != 1f)
            _distance = Mathf.Clamp(_distance / Mathf.Sqrt(gesture.Scale), MinimumCameraDistance, MaximumCameraDistance);

        UpdateCamera();
        AcceptEvent();

        return true;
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
            ApplyShortcutCamera(pose);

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

    internal sealed class OpeningModel(RosterMember member, CharacterAppearanceState appearance, CampusFootwearMode footwear, int profile) : IDisposable
    {
        private readonly CharacterModel.ConversationClothing _clothing = new(appearance.Clothing, footwear, null, appearance.Skirt);
        internal Action<float, float, double>? Face;
        internal Action<Func<int, Vector3?>?>? Gaze;
        internal Action<byte[], AauTanEdits>? Palette;
        internal int Profile { get; } = profile;
        internal CharacterLightingState Lighting { get; private set; } = null!;
        internal Transform3D? ShadowTransform { get; private set; }
        private bool Shadows { get; } = GameSettings.ShadowsEnabled;
        internal CharacterModel.BuildResult Built { get; private set; }

        public void Dispose()
        {
            Built.Model.Free();
        }

        internal OpeningModel Build(CharacterModel.PreparedEncounterModels snapshot)
        {
            var presentation = new CharacterModel.ConversationPresentation(_clothing, null)
            {
                Appearance = appearance with
                {
                    Skirt = null
                },
                Detached = true
            };

            Lighting = CharacterLightingState.Load(Profile);
            ShadowTransform = CharacterShadows.DirectionalTransform(Lighting.ShadowDirection);
            var lighting = new CharacterLightingBinding(Lighting, Lighting);
            Built = CharacterModel.Build(member, (int)appearance.Outfit, footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, RestingConversationClip, bindFaceAnimation: animate => Face = animate, bindGazeTarget: setter => Gaze = setter, bindPalette: update => Palette = update, lighting: lighting, conversation: presentation, preparedModels: snapshot);

            try
            {
                JoltGarment? cloth = Built.Model.GetNode<CharacterPhysics>("CharacterPhysics").Cloth;
                cloth?.PrepareBinding(false);
                OrderedCharacterMesh.PrepareDraws(Built.Model, cloth, Shadows && ShadowTransform is not null);

                return this;
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        internal bool Matches(RosterMember selected, int outfit, CharacterModel.ConversationClothing? clothing) => ReferenceEquals(member, selected) && (int)appearance.Outfit == outfit && clothing == _clothing && Built.Partner!.Matches(member, selected.ActiveAauAppearance);
    }

    internal enum OutfitView
    {
        Full,
        Face,
        Upper,
        Lower,
        Legs
    }

    private readonly record struct GazeBone(CharacterSkeleton Rig, int Index);
    private readonly record struct GazeRigVersion(CharacterSkeleton Rig, ulong Version);
}