using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original;
using AAReborn.Rendering;
using AAReborn.Settings;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview : TextureRect
{
    internal const float NativeVerticalFovRadians = 0.4f;
    private const int PreviewViewportWidth = 629;
    private const int PreviewViewportHeight = 584;
    private static readonly Vector2 CameraOrbitSensitivity = new(0.01f, 0.05f);
    private const float CameraTranslationSensitivity = 0.1f;
    private const float MinimumCameraDistance = 10;
    // DEVIATION: Creator allows close inspection of accessories beyond the native head framing distance.
    private const float CreatorMinimumCameraDistance = 0.5f;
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
    internal const float CreatorCameraDistance = 58;
    private const float HeadFocusHeight = 18;
    private const float HeadCameraDistance = 10;
    private const int MinimumViewportDimension = 2;
    private const float InitialBlinkDelay = 0.85f;
    private const int EyeTargetFrame = 19;
    private const string EyeTargetBone = "AS00_N_megane";
    private const string PelvisTargetBone = "a01_J_Kokan_010";
    private const float BlinkClosingSeconds = 0.08f;
    private const float BlinkOpeningSeconds = 0.14f;
    private const float BlinkTotalSeconds = 0.22f;
    private const float MinimumBlinkPauseSeconds = 1.5f;
    private const float BlinkPauseRangeSeconds = 3;
    private const float ConversationFocusHeight = 17;
    private const float DefaultFocusHeight = 11;
    private const float ConversationCameraDistance = 29;
    private const float DefaultCameraDistance = 60;

    private readonly SubViewport _viewport;
    private readonly Godot.Environment _displayEnvironment;
    private readonly Camera3D _camera;
    private readonly DirectionalLight3D _lightingPass;
    private readonly CharacterPreview? _conversationView;
    private CharacterPreview? _secondParticipant;
    private TextureRect? _backdrop;
    private MeshInstance3D? _encodedBackdrop;
    private Sprite3D? _creatorPivot;
    private readonly Label _unavailable = new()
    {
        Text = "3D preview unavailable",
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        MouseFilter = MouseFilterEnum.Ignore,
    };
    private Node3D? _model;
    private Node3D? _gazeTargetModel;
    private List<GazeRigVersion>? _gazeTargetRigs;
    private GazeBone? _eyeGazeTarget;
    private GazeBone? _pelvisGazeTarget;
    private bool _gazeTargetsDirty;
    private Action<byte[], AauTanEdits>? _updatePalette;
    private Action<AauSliderValue[]>? _updateAauSliders;
    private Action<CharacterAppearanceSettings?>? _updateAppearance;
    private Func<int, bool>? _changeUseCase;
    private Vector3 _focus;
    private float _yaw;
    private readonly CameraTouchGestures _cameraTouch = new();
    private float _pitch;
    private float _distance;
    private float ClosestCameraDistance => EditorInput ? CreatorMinimumCameraDistance : MinimumCameraDistance;
    private float _editorRightInset;
    private Input.MouseModeEnum? _mouseModeBeforeDrag;
    private Vector2 _cursorDragOrigin;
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
    private ConversationWardrobe? _conversationWardrobe;
    private CharacterFaceExpression? _conversationFace;
    private CharacterConversationAnimation? _editorAnimation;
    private float _editorEyeOpenness = CharacterFaceAnimation.OpennessCap;
    private uint _dirtyOutfitParts;

    private IReadOnlyList<CharacterMeshPart> _meshParts = [];
    private IReadOnlyList<CreatorModelTargets> _ruleTargets = [];

    internal IReadOnlyList<CreatorModelTargets> ModelRuleTargets()
    {
        return _ruleTargets;
    }

    private readonly record struct GazeBone(Skeleton3D Rig, int Index);
    private readonly record struct GazeRigVersion(Skeleton3D Rig, ulong Version);

    internal int EditorPoseNumber { get; private set; }
    internal int LastEditorPoseNumber { get; private set; }

    public CharacterPreview()
    {
        _viewport = new()
        {
            Name = "ModelViewport",
            Size = new Vector2I(PreviewViewportWidth, PreviewViewportHeight),
            OwnWorld3D = true,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        _camera = new()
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

    private HashSet<string>? _creatorTextureNames;
    internal IEnumerable<string> CreatorTextureNames => _creatorTextureNames ?? Enumerable.Empty<string>();

    internal IReadOnlyList<CharacterMeshPart> MeshParts
    {
        get
        {
            return _model is null ? _meshParts : CharacterMeshVisibility.Capture(_meshParts, _model, includeHiddenOutfits: EditorInput);
        }
        private set
        {
            _meshParts = value;
        }
    }

    internal void SetOutfitPreviewVisible(int outfitIndex, bool visible)
    {
        if (_model?.GetNodeOrNull<CharacterModel.EditorOutfitMeshes>(CharacterModel.EditorOutfitMeshes.NodeName(outfitIndex)) is { } outfit)
            outfit.Visible = visible;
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
    internal bool WardrobeEditor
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

    private bool ShowsActor => IsVisibleInTree() && PreviewAvailable;
    internal bool HasVisibleModel => ShowsActor || _secondParticipant?.ShowsActor == true;

    internal void FrameCreator()
    {
        _focus = new Vector3(0, CreatorFocusHeight, 0);
        _yaw = _pitch = 0;
        _distance = CreatorCameraDistance;
        UpdateCamera();
    }

    internal void ResizeEditorViewport(float rightInset)
    {
        if (!IsInsideTree())
        {
            return;
        }

        var scale = GetWindow().GetFinalTransform().Scale;
        float pixels = Mathf.Min(scale.X, scale.Y);
        float pixelWidth = Size.X * pixels;
        int roundedWidth = Mathf.RoundToInt(pixelWidth);
        int width = Math.Max(MinimumViewportDimension, roundedWidth);
        float pixelHeight = Size.Y * pixels;
        int roundedHeight = Mathf.RoundToInt(pixelHeight);
        int height = Math.Max(MinimumViewportDimension, roundedHeight);
        _viewport.Size = new(width, height);
        _editorRightInset = rightInset;
        UpdateEditorProjection();
    }

    private void UpdateEditorProjection()
    {
        if (_editorRightInset <= 0 || Size.Y <= 0)
            return;

        // Shift the optical center into the unobstructed area without changing the orbit or vertical field of view.
        float nearHeight = 2 * _camera.Near * Mathf.Tan(Mathf.DegToRad(_camera.Fov) * .5f);
        float shift = nearHeight * .5f * _editorRightInset / Size.Y;
        _camera.SetFrustum(nearHeight, new Vector2(shift, 0), _camera.Near, _camera.Far);
    }

    internal void SetEditorPoseNumber(int number)
    {
        ApplyEditorPose(number, restorePhotoPose: false);
    }

    internal void ApplyEditorPose(int number, bool restorePhotoPose, float? frame = null)
    {
        if (_editorAnimation is null || (uint)number > (uint)LastEditorPoseNumber)
            return;

        EditorPoseNumber = number;
        _editorAnimation.SelectClip(number, restorePhotoPose, frame);
    }

    internal void FrameHead()
    {
        // DEVIATION: the fixed Creator target could miss the face; frame the posed eyes when the rig supplies them.
        _focus = ConversationTarget(EyeTargetFrame) ?? new Vector3(0, HeadFocusHeight, 0);
        _yaw = _pitch = 0;
        _distance = HeadCameraDistance;
        UpdateCamera();
    }

    internal void RenderOnce()
    {
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    internal void SetBackdrop(Texture2D? texture, bool cover = false)
    {
        if (_backdrop is null)
        {
            const int backdropLayer = -1;
            var canvas = new CanvasLayer { Layer = backdropLayer };
            _viewport.AddChild(canvas);
            _backdrop = new TextureRect
            {
                ExpandMode = ExpandModeEnum.IgnoreSize,
                StretchMode = StretchModeEnum.Scale,
                MouseFilter = MouseFilterEnum.Ignore
            };
            canvas.AddChild(_backdrop);
            _displayEnvironment.BackgroundCanvasMaxLayer = backdropLayer;
            _encodedBackdrop = CharacterDrawOrder.EncodeBackdrop(_camera);
        }

        _viewport.TransparentBg = texture is null;
        _displayEnvironment.BackgroundMode = texture is null ? Godot.Environment.BGMode.ClearColor : Godot.Environment.BGMode.Canvas;
        _encodedBackdrop!.Visible = _backdrop.Visible = texture is not null;
        _backdrop.StretchMode = cover ? StretchModeEnum.KeepAspectCovered : StretchModeEnum.Scale;
        _backdrop.Texture = texture;
        _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    internal Image Capture()
    {
        return _viewport.GetTexture().GetImage();
    }

    internal static ShaderMaterial CreateCompositeMaterial()
    {
        return new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/character_preview_composite.gdshader")
        };
    }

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
            _viewport.Msaa3D = (Viewport.Msaa)ProjectSettings.GetSetting(
                "rendering/anti_aliasing/quality/msaa_3d", (int)Viewport.Msaa.Msaa8X).AsInt32();
        }
        else
        {
            ViewportResolution.FitWindow(_viewport, RenderSize);
        }

        _viewport.AddChild(new WorldEnvironment { Environment = _displayEnvironment });
        _viewport.AddChild(_camera);
        _viewport.AddChild(new CharacterDrawOrder { DirectionalShadowLight = _lightingPass });
        if (EditorInput && LoadCameraCenter() is { } pivotTexture)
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
        else if (CameraCenterMarker != null)
        {
            CameraCenterMarker.Texture = LoadCameraCenter();
        }

        _viewport.AddChild(_lightingPass);
        Material = CreateCompositeMaterial();
        Texture = _viewport.GetTexture();
    }

    public override void _ExitTree()
    {
        if (EditorInput)
            GetWindow().FocusExited -= ClearEditorHover;
        FinishSkinDecalDrag();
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
        {
            PrepareLighting(false);
        }
        if (group == "system" && settingKey == "show_focus_point" && !GameSettings.Instance.GetValue(group, settingKey).AsBool())
        {
            SetCameraMarkerVisible(false);
        }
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

    internal void Display(
        RosterMember selected,
        int useCase = 0,
        bool resetCamera = true,
        bool outdoorShoes = false,
        int? conversationClip = null,
        CharacterModel.EncounterOutfit? previewOutfit = null,
        CharacterModel.ConversationLiquid? conversationLiquid = null,
        CharacterModel.ConversationClothing? conversationClothing = null,
        CharacterModel.PreparedEncounterModels? preparedModels = null)
    {
        using var assetContext = new Assets.CharacterAssetContext(selected);
        var previousChest = EditorInput && !resetCamera ? _model?.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics") : null;
        int editorPoseNumber = EditorInput && !resetCamera ? EditorPoseNumber : 0;
        bool resetView = resetCamera && (_conversationView ?? _secondParticipant)?.PreviewAvailable != true;
        if (resetView)
        {
            (_conversationView ?? this)._conversationResetCamera = null;
            if (EditorInput)
            {
                _editorEyeOpenness = CharacterFaceAnimation.OpennessCap;
            }
        }
        ClearModel();
        _conversation = conversationClip.HasValue;
        _dirtyOutfitParts = 0;
        SetProcess(false);
        _unavailable.Hide();
        SetCameraMarkerVisible(false);
        try
        {
            var lighting = _conversationView != null ? _conversationView.PrepareLighting(false) : PrepareLighting(resetCamera);
            var wardrobeMode = (EditorInput || WardrobeEditor, resetCamera) switch
            {
                (false, _) => CharacterModel.WardrobePreviewMode.ReadOnly,
                (true, true) => CharacterModel.WardrobePreviewMode.Edit,
                (true, false) => CharacterModel.WardrobePreviewMode.KeepEditPose
            };
            var presentation = new CharacterModel.ConversationPresentation(conversationClothing, conversationLiquid);
            if (_conversation && conversationClothing is { } clothing)
                presentation = presentation with { Appearance = new CharacterAppearanceState((WardrobeSlot)useCase, clothing.State, selected.ActiveAauAppearance) { UseStoredStyle = true } };

            CharacterModel.CreatorPreviewBinding? creatorPreview = EditorInput
                ? new(
                    update => _updateShape = update,
                    update => _updateAppearance = update,
                    editorPoseNumber,
                    _creatorTextureNames ??= new(StringComparer.Ordinal))
                { BindPhotoFace = setter => _setPhotoFace = setter }
                : null;
            var built = CharacterModel.Build(selected, useCase, outdoorShoes, wardrobeMode, conversationClip,
                bindFaceAnimation: animate => _animateFace = animate,
                bindGazeTarget: setter => _setGazeTarget = setter,
                lighting: lighting,
                bindPalette: update => _updatePalette = update,
                previewOutfit: previewOutfit,
                creatorPreview: creatorPreview, conversation: presentation, preparedModels: preparedModels);
            if (presentation.Appearance.HasValue)
                _conversationWardrobe = new(selected, useCase, presentation);
            AttachModel(built);

            if (EditorInput)
            {
                if (PhotoPhysicsPaused)
                    SetModelPhysicsPaused(true);
                SetAccessories(selected.AccessoriesForLook(0));
                ApplyPhotoSettings();
                _editorAnimation?.RefreshPose();
                built.Model.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics")?.ApplyPose();
                built.Model.GetNodeOrNull<CharacterGlutePhysics>("GlutePhysics")?.ApplyPose();
                if (previousChest is not null)
                    built.Model.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics")?.KeepSpringMotion(previousChest);

                _animateFace?.Invoke(_editorEyeOpenness, 0, 0);
            }
            _blinkMeshes = OrdinaryBlinkMeshes(built.Model);
            if (resetCamera)
            {
                _blinkClock = -InitialBlinkDelay;
            }

            bool needsAnimationProcessing = EditorInput || _conversation || _blinkMeshes.Length > 0 || _wardrobeActions is not null;
            SetProcess(needsAnimationProcessing);
            if (resetView)
                (_conversationView ?? this).ResetCamera();

            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible;
            MouseFilter = _conversation ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
            Texture = _viewport.GetTexture();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
        {
            string previewFailureMessage = $"Could not preview '{selected.CardFilename}'. {error.Message}";
            GD.PushWarning(previewFailureMessage);
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            MouseFilter = MouseFilterEnum.Ignore;
            Texture = null;
            _unavailable.Show();
        }
        Show();
        UpdateConversationViewport();
    }

    private void AttachModel(CharacterModel.BuildResult built)
    {
        SetGazeTargetModel(null);
        _model = built.Model;
        MeshParts = built.MeshParts;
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
        // In a shared world the two independently animated BPS rigs must still collide only with themselves.
        if (_conversationView is not null)
            _model.GetNode<CharacterPhysics>("CharacterPhysics").UseUpperCollisionLayers = true;

        _viewport.AddChild(_model);
        if ((_conversationView ?? _secondParticipant) is { } otherActor)
            SetConversationPartner(otherActor);
    }

    private void ClearModel()
    {
        _accessories = [];
        _accessoryMounts?.Clear();
        _accessoryScenes?.Clear();
        if (_model is not null)
        {
            SetGazeTargetModel(null);
            _viewport.RemoveChild(_model);
            _model.QueueFree();
            _model = null;
        }
        _blinkMeshes = [];
        MeshParts = [];
        _ruleTargets = [];
        _ruleOverrides = null;
        _creatorTextureNames?.Clear();
        _wardrobeActions = null;
        _updatePalette = null;
        _updateAppearance = null;
        _changeUseCase = null;
        _updateShape = null;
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
        _nativeBlink = new();
        SetConversationVoice(null);
    }

    internal void FreezeAnimation()
    {
        SetProcess(false);
        if (_model is not null)
        {
            _model.ProcessMode = ProcessModeEnum.Disabled;
        }
    }
    private Action<byte[], RosterMember>? _updateShape;
    private Action<RosterMember>? _updateEyeTextures;
    internal Action<string?>? UpdateHairHighlight { get; private set; }

    internal void ApplyCreatorPreviewChanges(CreatorPreviewUpdate update)
    {
        if (update.Changes.EyeTextures)
            UpdateEyeTextures(update.Member);

        if (update.Changes.Palette)
            _updatePalette?.Invoke(update.AppearanceFields, update.Member.EditedTan);

        if (update.Changes.Shape)
        {
            _updateShape?.Invoke(update.AppearanceFields, update.Member);
            RefreshEditorMeshes();
        }
    }

    internal void UpdateAauSliders(AauSliderValue[] records)
    {
        _updateAauSliders?.Invoke(records);
    }

    internal void UpdateEyeTextures(RosterMember member)
    {
        _updateEyeTextures?.Invoke(member);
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

    private MeshInstance3D[] OrdinaryBlinkMeshes(Node3D model)
    {
        return EditorInput || _conversation ? [] : model.GetChildren().OfType<MeshInstance3D>()
            .Where(mesh => mesh.GetBlendShapeCount() > 0).ToArray();
    }

    private void RefreshEditorMeshes()
    {
        if (_model is null)
        {
            return;
        }

        if (!_accessories.IsEmpty)
            SetAccessories(_accessories);
        _blinkMeshes = OrdinaryBlinkMeshes(_model);
        CharacterLighting.ForModel(_model)?.Refresh();
        foreach (var shadows in _model.GetChildren().OfType<CharacterShadows>())
        {
            shadows.RefreshMeshes();
        }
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

    internal void SetConversationCamera(int cameraPresetIndex, int speakerHeight, int listenerHeight)
    {
        if (!_conversation || (uint)cameraPresetIndex >= CharacterConversationCamera.PresetCount || (uint)speakerHeight >= CharacterConversationCamera.HeightCount || (uint)listenerHeight >= CharacterConversationCamera.HeightCount)
        {
            return;
        }

        var table = Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_02.lst", optional: true) ??
            Assets.Instance.ReadRegisteredMember("jg2p00_", "jg2_00_00_02.lst");
        if (table is null)
        {
            return;
        }

        if (CharacterConversationCamera.Filename(
            table,
            cameraPresetIndex,
            speakerHeight,
            listenerHeight) is not { } name)
        {
            return;
        }

        var cameraBytes = Assets.Instance.ReadMember("jg2p01_00_00", name, optional: true) ??
            Assets.Instance.ReadRegisteredMember("jg2p01_", name);
        if (cameraBytes is null || CharacterConversationCamera.Read(cameraBytes) is not { } native ||
            native.Fov <= 0 || native.Fov >= Mathf.Pi)
        {
            return;
        }
        // 5B41E0: native row-vector Tz * RyRxRz * anchor. The conversation
        // camera's anchor starts as identity (4F2B80); these offsets are ICF data.
        var angles = new Vector3(native.Pitch, native.Yaw, native.Roll);
        var anchorPosition = new Vector3(native.AnchorX, native.AnchorY, native.AnchorZ);
        float fov = Mathf.RadToDeg(native.Fov);
        var pose = new GameCameraPose(
            angles,
            anchorPosition,
            native.Distance,
            fov);
        _conversationResetCamera = pose;
        ApplyShortcutCamera(pose);
    }

    internal void SetConversationVoice(AudioStreamPlayer? voice, VoiceMouth? mouth = null)
    {
        _voice = voice;
        _voiceMouth = mouth;
        mouth?.Reset();
    }

    internal void ApplyConversationWind(Vector3 direction, float strength)
    {
        if (_conversation && IsVisibleInTree())
            _model?.GetNode<CharacterPhysics>("CharacterPhysics").ApplyWind(direction, strength);
    }

    internal void PlaceConversationModel(float modelOffsetX, float yawDegrees)
    {
        if (_model is not { } model)
        {
            return;
        }

        var physics = model.GetNode<CharacterPhysics>("CharacterPhysics");
        // Joint references must be created after moving the model into its conversation placement.
        physics.RebuildForPose(
            () =>
            {
                model.Position = new(modelOffsetX, 0, 0);
                model.RotationDegrees = new(0, yawDegrees, 0);
            });
    }

    internal void TurnConversationModel(float yawDegrees)
    {
        if (_model is not { } model)
        {
            return;
        }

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
            foreach (var rig in _gazeTargetRigs!)
                if (rig.Rig.GetVersion() != rig.Version)
                {
                    _gazeTargetsDirty = true;
                    break;
                }

        if (_gazeTargetsDirty)
            BindGazeTargets(model);

        var target = frame == EyeTargetFrame ? _eyeGazeTarget : _pelvisGazeTarget;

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
        var rigs = _gazeTargetRigs ??= [];
        rigs.Clear();
        _eyeGazeTarget = null;
        _pelvisGazeTarget = null;
        int childCount = model.GetChildCount();
        for (int child = 0; child < childCount; child++)
        {
            if (model.GetChild(child) is not Skeleton3D rig)
                continue;

            rigs.Add(new(rig, rig.GetVersion()));
            if (_eyeGazeTarget is null && rig.FindBone(EyeTargetBone) is var eye && eye >= 0)
                _eyeGazeTarget = new(rig, eye);
            if (_pelvisGazeTarget is null && rig.FindBone(PelvisTargetBone) is var pelvis && pelvis >= 0)
                _pelvisGazeTarget = new(rig, pelvis);
            if (_eyeGazeTarget is not null && _pelvisGazeTarget is not null)
                break;
        }

        _gazeTargetsDirty = false;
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
            if (_voice is { } voice && IsInstanceValid(voice))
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
            SamplePendingSkinDecal();
            _editorEyeOpenness = _photoActive ? _photoEyes : _nativeBlink.Update(delta);
            _animateFace?.Invoke(_editorEyeOpenness, _photoActive ? _photoMouth : 0, delta);
            UpdateSkinDecalGizmo();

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

    internal bool HandlesCameraButton(InputEvent inputEvent)
    {
        return _model is not null && IsVisibleInTree() &&
        MakeInputLocal(inputEvent) is InputEventMouseButton mouse && _HasPoint(mouse.Position);
    }

    public override void _Input(InputEvent inputEvent)
    {
        if (_decalDrag is not null && !_decalTouch.HasValue && inputEvent is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } decalRelease)
            ReleaseSkinDecal(MakeCanvasPositionLocal(decalRelease.Position), decalRelease.ShiftPressed);

        if (_mouseModeBeforeDrag.HasValue && inputEvent is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left or MouseButton.Right } release && (release.ButtonMask & CameraDragButtons) == 0)
            EndCursorCapture();

        if (EditorInput || _conversation || inputEvent is not InputEventKey keyEvent || !HandleViewShortcut(keyEvent))
        {
            return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _GuiInput(InputEvent inputEvent)
    {
        if (_model is null && _secondParticipant?.ShowsActor != true)
        {
            return;
        }

        if (EditorInput)
        {
            bool handled = HandleSkinDecalInput(inputEvent) || PickPhotoBone(inputEvent) || HandleRuleGizmo(inputEvent);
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

        if (OS.HasFeature("android") && (EditorInput || WardrobeEditor) && HandleCameraTouch(inputEvent))
            return;

        if (inputEvent is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            int direction = wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
            float wheelDistance = EditorInput
                ? _distance * Mathf.Pow(CreatorWheelDistanceFactor, direction * (wheel.Factor > 0f ? wheel.Factor : 1f))
                : _distance - direction * CameraWheelStep;
            _distance = Mathf.Clamp(wheelDistance, ClosestCameraDistance, MaximumCameraDistance);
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
            if (CameraCenterMarker is { Visible: true })
                UpdateCamera();

            return;
        }
        if (inputEvent is not InputEventMouseMotion motion)
        {
            return;
        }

        var buttons = motion.ButtonMask & CameraDragButtons;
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
        var window = GetWindow();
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
            OrbitCamera(gesture.Orbit * CameraOrbitSensitivity);
        if (gesture.Pan != Vector2.Zero)
            TranslateFocus(gesture.Pan * CameraTranslationSensitivity);
        if (gesture.Scale != 1f)
            _distance = Mathf.Clamp(_distance / gesture.Scale, ClosestCameraDistance, MaximumCameraDistance);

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
        float focusHeight = _conversation ? ConversationFocusHeight : DefaultFocusHeight;
        _focus = new Vector3(0, focusHeight, 0);
        _yaw = _pitch = 0;
        _roll = 0;
        _distance = _conversation ? ConversationCameraDistance : DefaultCameraDistance;
        UpdateCamera();
    }

    private void SetCameraMarkerVisible(bool dragging)
    {
        if (_creatorPivot is null && CameraCenterMarker is null)
            return;

        bool visible = dragging && (GameSettings.Instance?.GetValue("system", "show_focus_point").AsBool() ?? true);
        if (_creatorPivot is not null)
            _creatorPivot.Visible = visible;
        else if (CameraCenterMarker is not null)
            CameraCenterMarker.Visible = visible;
    }

    private void UpdateCamera()
    {
        if (_photoActive)
            PhotoCameraMoved?.Invoke();
        var angles = new Vector3(_pitch, _yaw, _roll);
        var orbit = Basis.FromEuler(angles);
        var cameraPosition = _focus + orbit.Z * _distance;
        _camera.Transform = new Transform3D(orbit, cameraPosition);
        if (_creatorPivot is not null)
        {
            _creatorPivot.Position = _focus;
            _creatorPivot.Scale = Vector3.One * Mathf.Min(1f, _distance / HeadCameraDistance);
        }
        if (CameraCenterMarker != null)
        {
            // The native marker is a two-unit billboard at the center of projection.
            float halfFov = Mathf.DegToRad(_camera.Fov) * 0.5f;
            float diameter = Size.Y / (Mathf.Tan(halfFov) * _distance);
            CameraCenterMarker.Size = new Vector2(diameter, diameter);
            CameraCenterMarker.Position = Position + (Size - CameraCenterMarker.Size - new Vector2(_editorRightInset, 0)) * 0.5f;
        }
    }

    private void TranslateFocus(Vector2 delta)
    {
        var angles = new Vector3(0, _yaw, 0);
        var horizontal = Basis.FromEuler(angles) * new Vector3(delta.X, 0, delta.Y);
        float groundX = _focus.X + horizontal.X;
        float groundY = _focus.Z + horizontal.Z;
        // DEVIATION: Creator uses wider pan bounds so the pivot can reach an outstretched hand.
        var ground = new Vector2(groundX, groundY).LimitLength(EditorInput ? CreatorPanRadius : MaximumFocusRadius);

        _focus.X = ground.X;
        _focus.Z = ground.Y;
    }

    private void TranslateCamera(Vector2 delta)
    {
        float distance = _distance + delta.X;
        _distance = Mathf.Clamp(distance, ClosestCameraDistance, MaximumCameraDistance);
        float height = _focus.Y - delta.Y;
        _focus.Y = EditorInput ? Mathf.Clamp(height, CreatorMinimumFocusHeight, CreatorMaximumFocusHeight) : Mathf.Clamp(height, 0, MaximumFocusHeight);
    }

    internal static Texture2D? LoadCameraCenter()
    {
        try
        {
            if (Assets.Instance.ReadMember("base", "centerXX.xx") is not { } markerModelBytes ||
                !Assets.Instance.ReadModel(markerModelBytes).Textures.TryGetValue("Target.tga", out var markerTextureBytes))
            {
                return null;
            }

            using var image = new Image();

            return image.LoadTgaFromBuffer(markerTextureBytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            string markerLoadFailureMessage = $"Could not load the wardrobe camera marker. {error.Message}";
            GD.PushWarning(markerLoadFailureMessage);

            return null;
        }
    }
}
