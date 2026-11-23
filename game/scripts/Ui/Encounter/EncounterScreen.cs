using System.Buffers.Binary;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Modules.Compatibility.AA2U;
using AAReborn.Rendering;
using AAReborn.Settings;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen : Control
{
    internal Func<double, bool>? PublicReactionStopsEncounter
    {
        get; set;
    }

    private static readonly Vector2I FrameSize = new(1280, 720);
    private const int EndButtonInset = 10;
    private const int CameraFloatCount = 8;
    private const float CameraFarDistance = 200;
    private const int BackgroundBarHeight = 96;
    private const float BackgroundBlueChannel = 25f / 255;
    private const float BackgroundDimOpacity = 0.6f;
    private const int BackgroundCanvasLayer = -1;
    private EncounterMotion _motion = null!;
    private AauModuleRuntime? _modules;
    private bool _moduleEncounterStarted;
    private bool _moduleEncounterEnded;
    private IReadOnlyList<EncounterStyle> _styles = [];
    private CampusEncounterRequest _request = null!;
    private int _playerSeat;
    private Node3D? _male;
    private Camera3D _camera = null!;
    private GameCameraPose _resetCamera;
    private GameCameraPose _cameraPose;
    private Node3D _stage = null!;
    private Control _background = null!;
    private TextureButton _endButton = null!;
    private Node3D? _prop;
    private string? _propMember;
    private EncounterStyle? _style;
    private bool _swapped;
    private double _elapsed;
    private bool _ending;

    internal event Action? EndRequested;
    internal event Action? SelectCueRequested;
    internal event Action<EncounterStyle, bool>? PositionChanged;
    internal event Action<CampusThreeCharacterEncounter>? ThreeCharacterEncounterStarted;
    internal bool InitiatorIsPrimary => _motion.InitiatorIsPrimary;
    internal CampusEncounterSession Session
    {
        get;
        private init;
    } = null!;

    internal static EncounterScreen Build(
        CampusEncounterRequest request,
        RosterMember initiator,
        RosterMember recipient,
        int playerSeat,
        Control backdrop,
        CampusEncounterSession session,
        IReadOnlyList<EncounterStyle> styles,
        CampusPeriod period = CampusPeriod.BeforeClass)
    {
        EncounterMotion? motion = null;
        Texture2D endButtonTexture;
        GameCameraPose camera;
        EncounterLighting lightingState;
        var modules = GameSession.Instance?.Modules;
        try
        {
            initiator.Liquid.Skin.Clear();
            recipient.Liquid.Skin.Clear();
            endButtonTexture = Assets.Instance.Texture("sph_99_00_00.tga") ??
                throw new InvalidDataException("The original End button artwork is missing.");
            // Native original slot zero is the context player, unless flag 0x80000
            // reverses the initial ordering. Role swaps do not change this identity.
            bool initiatorFirst = session.OriginalFirstIsInitiator(playerSeat);
            modules?.SetEncounterActorSlots(initiatorFirst
                ? new(request.InitiatorSeat, request.RecipientSeat)
                : new(request.RecipientSeat, request.InitiatorSeat));
            lightingState = new EncounterLighting(period, initiatorFirst);
            motion = EncounterMotion.Build(
                new(initiator, lightingState.InitiatorBinding, modules?.ModelAppearance(request.InitiatorSeat, initiator)),
                new(recipient, lightingState.RecipientBinding, modules?.ModelAppearance(request.RecipientSeat, recipient)),
                request.Route);
            motion.SetProtection(session.Condom);
            FormattableString cameraName = $"cam_intro_{motion.IntroMotionSlot:00}.icf";
            string member = FormattableString.Invariant(cameraName);
            camera = LoadCamera(member) ?? throw new FileNotFoundException($"The original encounter camera '{member}' is missing.", member);
        }
        catch
        {
            modules?.SetEncounterActorSlots(null);
            motion?.DespawnModels();
            motion?.Initiator.Free();
            motion?.Recipient.Free();
            backdrop.Free();
            throw;
        }

        var screen = new EncounterScreen
        {
            Name = "EncounterScreen",
            _motion = motion,
            _modules = modules,
            _styles = styles,
            _request = request,
            _playerSeat = playerSeat,
            Session = session,
            _male = initiator.Gender == 0 ? motion.Initiator : recipient.Gender == 0 ? motion.Recipient : null,
            _liquidMember = initiator.Gender == 1 ? initiator : recipient,
            _lighting = lightingState,
        };
        screen.AddModels(camera, backdrop);
        screen.ApplyBodyVisibility();
        var prop = OriginalEncounterCatalog.IntroProp(request.EncounterRoom, motion.IntroMotionSlot, Assets.Instance.ReadMember);
        screen.SetProp(prop);
        screen.AddEndButton(endButtonTexture);
        screen.AddEncounterControls(styles);
        screen.InitializeEncounterAudio(initiator, recipient);
        screen.InitializeEncounterFeedback(initiator, recipient);
        screen.InitializePreferenceHearts();
        screen.RotateLighting();
        screen.SynchronizeEncounterAi();

        return screen;
    }

    private static void AddBackgroundPresentation(Control background)
    {
        // 43B5F0 enters view state3 through 4F16D0; 4F1850 draws these
        // background masks and tint before the detailed encounter actors.
        var barSize = new Vector2(FrameSize.X, BackgroundBarHeight);
        var top = new ColorRect
        {
            Name = "BackgroundTopBar",
            Size = barSize,
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        var bottom = new ColorRect
        {
            Name = "BackgroundBottomBar",
            Position = new Vector2(0, FrameSize.Y - BackgroundBarHeight),
            Size = barSize,
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        var dim = new ColorRect
        {
            Name = "BackgroundDim",
            Color = new Color(
                0,
                0,
                BackgroundBlueChannel,
                BackgroundDimOpacity),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        background.AddChild(top);
        background.AddChild(bottom);
        background.AddChild(dim);
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private static GameCameraPose? LoadCamera(string member)
    {
        if (Assets.Instance.ReadMember("jg2p09_01_00", member) is not { } cameraBytes)
        {
            return null;
        }

        Span<float> cameraComponents = stackalloc float[CameraFloatCount];
        if (cameraBytes.Length < cameraComponents.Length * sizeof(float))
        {
            string truncatedCameraMessage = $"The original encounter camera '{member}' is truncated.";
            throw new InvalidDataException(truncatedCameraMessage);
        }

        for (int componentIndex = 0; componentIndex < cameraComponents.Length; componentIndex++)
        {
            int componentByteOffset = componentIndex * sizeof(float);
            var encoded = cameraBytes.AsSpan(componentByteOffset);
            cameraComponents[componentIndex] = BinaryPrimitives.ReadSingleLittleEndian(encoded);
            if (!float.IsFinite(cameraComponents[componentIndex]))
            {
                string invalidCoordinatesMessage = $"The original encounter camera '{member}' has invalid coordinates.";
                throw new InvalidDataException(invalidCoordinatesMessage);
            }
        }
        if (cameraComponents[4] is <= 0 or >= Mathf.Pi)
        {
            string invalidFieldOfViewMessage = $"The original encounter camera '{member}' has an invalid field of view.";
            throw new InvalidDataException(invalidFieldOfViewMessage);
        }

        // 0x5B41E0 composes the local Z dolly, yaw/pitch/roll and scene anchor.
        var angles = new Vector3(cameraComponents[0], cameraComponents[1], cameraComponents[2]);
        var cameraTarget = new Vector3(cameraComponents[5], cameraComponents[6], cameraComponents[7]);
        float fov = Mathf.RadToDeg(cameraComponents[4]);

        return new(
            angles,
            cameraTarget,
            cameraComponents[3],
            fov);
    }

    private void AddModels(GameCameraPose camera, Control backdrop)
    {
        var viewport = new SubViewport
        {
            Name = "EncounterViewport",
            Size = FrameSize,
            OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible,
        };
        AddChild(viewport);
        ViewportResolution.FitWindow(viewport, FrameSize);
        // Native additive meshes blend against the room already in the frame.
        // A transparent intermediate instead turns their alpha into an opaque gray overlay.
        var backgroundLayer = new CanvasLayer
        {
            Name = "EncounterBackgroundLayer",
            Layer = BackgroundCanvasLayer,
        };
        viewport.AddChild(backgroundLayer);
        var background = new Control
        {
            Name = "EncounterBackground",
            Size = FrameSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _background = background;
        backgroundLayer.AddChild(background);
        background.AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddBackgroundPresentation(background);
        viewport.SizeChanged += ResizeBackground;
        ResizeBackground();
        var environment = new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Canvas,
                BackgroundCanvasMaxLayer = BackgroundCanvasLayer,
            },
        };
        viewport.AddChild(environment);
        _stage = new Node3D
        {
            Name = "Stage"
        };
        viewport.AddChild(_stage);
        _stage.AddChild(_motion.Initiator);
        _stage.AddChild(_motion.Recipient);
        _camera = new Camera3D
        {
            Name = "EncounterCamera",
            Current = true,
            KeepAspect = Camera3D.KeepAspectEnum.Height,
            Far = CameraFarDistance,
        };
        _resetCamera = camera;
        ApplyCamera(_resetCamera);
        viewport.AddChild(_camera);
        _lightingPass = CharacterShadows.CreateLight();
        viewport.AddChild(_lightingPass);
        _lighting.Source.Changed += ApplyShadowLight;
        ApplyShadowLight();

        var viewportTexture = new TextureRect
        {
            Name = "Models",
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = viewport.GetTexture(),
        };
        AddChild(viewportTexture);
        viewportTexture.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddCameraMarker();

        void ResizeBackground()
        {
            float scaleX = viewport.Size.X / (float)FrameSize.X;
            float scaleY = viewport.Size.Y / (float)FrameSize.Y;
            backgroundLayer.Scale = new Vector2(scaleX, scaleY);
        }
    }

    public override void _Ready()
    {
        _motion.Sample(0);
        GameSettings.Instance.ValueChanged += ApplyLiveSettings;
    }

    private void ApplyLiveSettings(string group, string settingKey)
    {
        if (group == "sound")
        {
            foreach (var speaker in _encounterSpeakers)
            {
                ApplyEncounterVoiceVolume(speaker);
            }

            return;
        }
        if (group != "system")
        {
            return;
        }

        switch (settingKey)
        {
            case "show_current_character":
            case "show_partner":
                ApplyBodyVisibility();
                break;
            case "show_shadows":
                ApplyShadowLight();
                break;
            case "show_3d_objects":
                RefreshProp();
                break;
            case "boy_transparency_enabled":
                _motion.ApplyDisplaySettings(true);
                break;
            case "boy_opacity":
            case "boy_red":
            case "boy_green":
            case "boy_blue":
                _motion.ApplyDisplaySettings(false);
                break;
            case "show_outlines":
            case "show_body_detail":
            case "show_focus_point":
                RefreshCameraMarker();
                break;
            case "show_background_characters":
            case "click_to_move_focus":
            case "auto_reset_camera":
                break;
            default:
                throw new InvalidOperationException($"Unknown system setting '{settingKey}'.");
        }
    }

    public override void _Process(double delta)
    {
        if (ProcessInterruption(delta))
        {
            return;
        }

        SynchronizeEncounterAi();
        TickEncounterAudio(delta);
        TickEncounterEffects();
        TickPreferenceHearts(delta);
        if (_ending || _paused)
        {
            TickEncounterFaces(delta);
            if (!_ending)
            {
                TickEncounterQueuedAudio();
            }

            return;
        }

        if (!_finishing && PublicReactionStopsEncounter?.Invoke(delta) == true)
        {
            RequestEnd();

            return;
        }

        if (_modules?.ConsumeEncounterSwap() == true)
        {
            TrySwapRoles();
            if (_ending)
                return;
        }

        UpdateEndingPlaybackSpeed(delta);
        _elapsed += delta * _speed;
        if (!OutsideFinishEffectActive && _style is { Category: < (int)EncounterStyleCategory.CaressClimax })
        {
            SampleLoop(delta);
            EncounterAudioMotionBoundary();
        }
        else
        {
            SampleEndingMotion(delta);
        }

        TickEncounterFaces(delta);
        TickOutsideFinishEffect(delta);
        UpdateEndingSequence();
        TickEncounterQueuedAudio();
        if (!_ending && !_moduleEncounterStarted && _modules is { } modules)
        {
            _moduleEncounterStarted = true;
            modules.StartEncounter(CurrentModuleRoles(), Session);
            SynchronizeEncounterAi();
        }

        if (_appliedInputMode != EncounterInputMode.Manual)
            TickEncounterAi(Time.GetTicksMsec() / AiMillisecondsPerSecond);
    }

    private bool TrySwapRoles()
    {
        if (_style is { Category: < (int)EncounterStyleCategory.CaressClimax } style)
            return ChangePosition(style, !_swapped, recordStyle: false);

        try
        {
            if (_style is null)
            {
                _motion.SwapIntro(_request.Route);
                _elapsed = 0;
                if (LoadCamera(FormattableString.Invariant($"cam_intro_{_motion.IntroMotionSlot:00}.icf")) is { } camera)
                {
                    _resetCamera = camera;
                    if (GameSettings.Instance.GetValue("system", "auto_reset_camera").AsBool())
                        ApplyCamera(camera);
                }
                RefreshProp();
            }
            else
            {
                _motion.SwapDuringTerminal();
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            return false;
        }

        _swapped = !_swapped;
        _modules?.UpdateEncounterRoles(CurrentModuleRoles());
        ApplyBodyVisibility();
        RefreshPreferenceHearts();

        return true;
    }

    private bool CanChangePosition(EncounterStyle style)
    {
        return PositionControlsAvailable() && Session.CanSelectPosition(style);
    }

    private bool PositionControlsAvailable()
    {
        return !_ending && !_finishing && !_encounterControlsLocked && !_encounterInterruptionPending;
    }

    private bool ChangePosition(EncounterStyle style, bool swapped, bool recordStyle)
    {
        if (!PositionControlsAvailable() || recordStyle && !Session.CanSelectPosition(style))
        {
            return false;
        }

        bool initiatorPrimary = _motion.PreviewInitiatorIsPrimary(style, swapped);
        if (Session.TryRefuseStyle(style, initiatorPrimary))
        {
            RequestEnd();

            return false;
        }

        // Both button paths reach 0x48197F after checking refusal. The swap button updates the native role pointers first.
        if (_modules is { } modules)
        {
            var roles = CurrentModuleRoles();
            if (swapped != _swapped)
            {
                roles = new(roles.Passive, roles.Active);
                modules.UpdateEncounterRoles(roles);
            }
            style = modules.ResolveEncounterPosition(style, _styles, Session.PairMode, roles);
        }

        var previousStyle = _style;
        bool previousPrimary = _motion.InitiatorIsPrimary;
        int previousPreferenceRoleMask = previousStyle is null ? 0 : CurrentClimaxRoleMask(previousStyle);
        GameCameraPose? camera;
        int[] sequence;
        try
        {
            string cameraName = $"cam_{style.Stem}.icf";
            camera = LoadCamera(cameraName);
            sequence = style.Category >= (int)EncounterStyleCategory.CaressClimax ? OriginalEncounterCatalog.LoadMotionSlots("【絶頂】", Assets.Instance.ReadMember) : [];
            int? slot = sequence.Length > 0 ? sequence[0] : null;
            _motion.StartPosition(
                style,
                slot,
                swapRoles: swapped,
                initiatorExperienced: Session.Initiator.Experienced,
                recipientExperienced: Session.Recipient.Experienced);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            _modules?.UpdateEncounterRoles(CurrentModuleRoles());
            string message = $"Could not load encounter position '{style.Stem}'. {error.Message}";
            GD.PushWarning(message);

            return false;
        }

        _swapped = swapped;
        _modules?.UpdateEncounterRoles(CurrentModuleRoles());
        CancelOutsideFinishEffect();
        if (previousStyle is { Category: >= (int)EncounterStyleCategory.CaressClimax } && _endingPhase == (int)EncounterEndingPhase.Completion)
        {
            Session.LeaveCompletion(
                previousStyle,
                previousPrimary,
                previousPreferenceRoleMask,
                completed: false);
        }
        if (style.Category < (int)EncounterStyleCategory.CaressClimax)
        {
            Session.EnterOrdinaryPosition();
        }
        _style = style;
        _elapsed = 0;
        ResetLoopVariation();
        float yaw = Mathf.DegToRad(style.YawDegrees);
        var basis = new Basis(Vector3.Up, yaw);
        _stage.Transform = new Transform3D(basis, style.Placement);
        _motion.Sample(0);
        ApplyBodyVisibility();
        if (camera is { } pose)
        {
            _resetCamera = pose;
            if (GameSettings.Instance.GetValue("system", "auto_reset_camera").AsBool())
            {
                ApplyCamera(pose);
            }
        }
        string? prop = OriginalEncounterCatalog.StyleProp(_request.EncounterRoom, style.Prop, Assets.Instance.ReadMember);
        SetProp(prop);
        if (recordStyle || !ReferenceEquals(previousStyle, style))
        {
            bool completeImmediately = style.Category < (int)EncounterStyleCategory.CaressClimax;
            Session.RecordStyle(style, _motion.InitiatorIsPrimary, complete: completeImmediately);
        }

        if (sequence.Length > 0)
        {
            BeginEndingSequence(sequence);
        }

        RefreshPreferenceHearts();
        EncounterAudioPositionChanged(previousStyle, style);
        PositionChanged?.Invoke(style, _motion.InitiatorIsPrimary);

        return true;
    }

    private bool TryWardrobe(EncounterWardrobeControl wardrobeCommand)
    {
        var wardrobeState = _motion.WardrobeState(wardrobeCommand);
        if (_ending || _finishing || !wardrobeState.Visible || !wardrobeState.Enabled)
        {
            return false;
        }

        try
        {
            _motion.ChangeWardrobe(wardrobeCommand);
            _motion.Sample(_elapsed);

            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string message = $"Could not load encounter wardrobe variation. {error.Message}";
            GD.PushWarning(message);

            return false;
        }
    }

    private void ApplyCamera(GameCameraPose pose)
    {
        _cameraPose = pose;
        var basis = Basis.FromEuler(pose.Angles);
        var origin = pose.Target + basis.Z * pose.Dolly;
        _camera.Transform = new Transform3D(basis, origin);
        _camera.Fov = pose.Fov;
        RefreshCameraMarker();
    }

    private void ApplyBodyVisibility()
    {
        var settings = GameSettings.Instance;
        bool playerVisible = settings.GetValue("system", "show_current_character").AsBool();
        bool partnerVisible = settings.GetValue("system", "show_partner").AsBool();
        _motion.Initiator.Visible = _request.InitiatorSeat == _playerSeat ? playerVisible : partnerVisible;
        _motion.Recipient.Visible = _request.RecipientSeat == _playerSeat ? playerVisible : partnerVisible;
    }

    private void SetProp(string? member)
    {
        if (!GameSettings.Instance.GetValue("system", "show_3d_objects").AsBool())
        {
            member = null;
        }

        if (member == _propMember)
        {
            return;
        }

        try
        {
            // 493BB0 loads a new prop's authored XL matrices. It is not rotated
            // with the actors until the next explicit 483870 update.
            _lighting.Prop.Reset();
            Node3D? prop = member is null ? null : EncounterProps.Build(member, _lighting.PropBinding);
            _prop?.Hide();
            _prop?.QueueFree();
            _prop = prop;
            _propMember = member;
            if (prop is not null)
            {
                _stage.AddChild(prop);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string message = $"Could not load encounter prop '{member}'. {error.Message}";
            GD.PushWarning(message);
        }
    }

    private void RefreshProp()
    {
        string? member = _style is { } style
            ? OriginalEncounterCatalog.StyleProp(_request.EncounterRoom, style.Prop, Assets.Instance.ReadMember)
            : OriginalEncounterCatalog.IntroProp(_request.EncounterRoom, _motion.IntroMotionSlot, Assets.Instance.ReadMember);
        SetProp(member);
    }

    private void AddEndButton(Texture2D art)
    {
        float buttonY = FrameSize.Y - EndButtonInset - art.GetHeight();
        _endButton = new TextureButton
        {
            Name = "End",
            AccessibilityName = "End",
            TextureNormal = art,
            TextureDisabled = art,
            Position = new Vector2(EndButtonInset, buttonY),
        };
        AddChild(_endButton);
        _endButton.Pressed += EndFromPlayer;
        RefreshPlayerEndButton();

        void EndFromPlayer()
        {
            if (!PlayerExitDisabled())
                RequestEnd();
        }
    }

    private bool PlayerExitDisabled()
    {
        return _ending || _finishing || _encounterInterruptionPending || _encounterInterruptionOverlay is not null
            || CurrentEncounterInputMode() == EncounterInputMode.AiExitLocked;
    }

    private void RefreshPlayerEndButton()
    {
        SetEncounterButtonEnabled(_endButton, !PlayerExitDisabled());
    }

    private void RequestEnd()
    {
        if (_ending || _finishing)
            return;

        _ending = true;
        _encounterAi = null;
        StopEncounterAudio();
        _endButton.Disabled = true;
        if (_moduleEncounterStarted)
            GameSession.Instance.Social.RecordEncounterEndSnapshot(Session);

        EndModuleEncounter();
        EndRequested?.Invoke();
    }

    private AauEncounterRoles CurrentModuleRoles()
    {
        return _motion.InitiatorIsPrimary
            ? new(_request.InitiatorSeat, _request.RecipientSeat)
            : new(_request.RecipientSeat, _request.InitiatorSeat);
    }

    private void EndModuleEncounter()
    {
        if (_moduleEncounterEnded)
            return;

        _moduleEncounterEnded = true;
        _modules?.EndEncounter(Session.UsesEncounterAi, _moduleEncounterStarted);
    }
}
