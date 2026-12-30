using System.Numerics;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Settings;
using Godot;
using CharacterDrawOrder = AAReborn.Rendering.Characters.Shared.Materials.CharacterDrawOrder;
using CharacterPhysics = AAReborn.Rendering.Characters.Shared.Physics.CharacterPhysics;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;
using Environment = Godot.Environment;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview : TextureRect
{
    private const int PreviewViewportWidth = 629;
    private const int PreviewViewportHeight = 584;
    private const float InitialBlinkDelay = 0.85f;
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
    private MeshInstance3D? _encodedBackdrop;
    private Node3D? _model;
    private NativeBlink _nativeBlink = new();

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

        _displayEnvironment = CharacterDisplayEnvironment.Create();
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

    internal Vector2I RenderSize { get; init; } = new(PreviewViewportWidth, PreviewViewportHeight);

    internal bool FixedResolution { get; init; }

    internal bool ConversationPreview { get; init; }

    internal bool PreviewAvailable => _model is not null && !_unavailable.Visible;

    private bool ShowsActor => IsVisibleInTree() && PreviewAvailable;
    internal bool HasVisibleModel => ShowsActor || _secondParticipant?.ShowsActor == true;

    internal CharacterModel.PreparedEncounterModels? PartnerModels { get; private set; }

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
            _encodedBackdrop = CharacterDisplayEnvironment.EncodeBackdrop(_camera);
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
        Material = CreateCompositeMaterial();

        if (FixedResolution)
        {
            _viewport.Size = RenderSize;
            _viewport.Msaa3D = (Viewport.Msaa)ProjectSettings.GetSetting("rendering/anti_aliasing/quality/msaa_3d", (int)Viewport.Msaa.Msaa8X).AsInt32();
        }
        else
        {
            ViewportResolution.FitWindow(_viewport, RenderSize, EditorInput ? null : this, ConversationPreview ? ApplyGsr : null);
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
        Texture = _viewport.GetTexture();
    }

    private void ApplyGsr(bool enabled)
    {
        ((ShaderMaterial)Material).SetShaderParameter("use_gsr", enabled);
    }

    public override void _ExitTree()
    {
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

        if (_conversation)
            OrderedCharacterMesh.InViewport(_viewport).Outlines ??= new OrderedCharacterMesh.OutlineOrder();

        _dirtyOutfitParts = 0;
        SetProcess(false);
        _unavailable.Hide();
        SetCameraMarkerVisible(false);

        try
        {
            OpeningModel? opening = _opening;
            _opening = null;

            if (opening is not null && (opening.Profile != LightingProfile || conversationClip != opening.Clip || conversationLiquid is not null || !opening.Matches(selected, useCase, conversationClothing)))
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

            CharacterModel.PreviewBinding? previewBinding = EditorInput
                ? new CharacterModel.PreviewBinding(BindCreatorShape, editorPoseNumber, _creatorTextureNames ??= new HashSet<string>(StringComparer.Ordinal))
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
                built = CharacterModel.Build(selected, useCase, outdoorShoes, wardrobeMode, conversationClip, bindFaceAnimation: animate => _animateFace = animate, bindGazeTarget: setter => _setGazeTarget = setter, lighting: lighting, bindPalette: update => _updatePalette = update, previewOutfit: previewOutfit, previewBinding: previewBinding, conversation: presentation, preparedModels: preparedModels);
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

    internal CharacterModel.PreparedEncounterModels? TakePartnerModels()
    {
        CharacterModel.PreparedEncounterModels? partner = PartnerModels;
        SetProcess(false);
        ClearModel(true);

        return partner;
    }

    private void ClearModel(bool transfer = false)
    {
        PartnerModels = null;

        if (_model is not null)
        {
            SetGazeTargetModel(null);

            if (!transfer)
            {
                _viewport.RemoveChild(_model);
                _model.QueueFree();
            }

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

    private ulong[] OrdinaryBlinkMeshes(Node3D model)
    {
        return EditorInput || _conversation ? [] : model.GetChildren().OfType<MeshInstance3D>().Where(static mesh => mesh.GetBlendShapeCount() > 0).Select(static mesh => mesh.GetInstanceId()).ToArray();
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
}