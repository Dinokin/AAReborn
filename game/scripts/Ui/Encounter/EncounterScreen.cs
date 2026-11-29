using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering;
using AAReborn.Settings;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Campus.Dialogue;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen : Control
{
    internal sealed record BuildContext(CampusEncounterSession Session, IReadOnlyList<EncounterStyle> Styles, CampusPeriod Period);

    internal Func<double, bool>? PublicReactionStopsEncounter
    {
        get; set;
    }

    private static readonly Vector2I FrameSize = new(1280, 720);
    private const int EndButtonInset = 10;
    private const float CameraFarDistance = 200;
    private const int BackgroundBarHeight = 96;
    private const float BackgroundBlueChannel = 25f / 255;
    private const float BackgroundDimOpacity = 0.6f;
    private const int BackgroundCanvasLayer = -1;
    private EncounterMotion _motion = null!;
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
    private double _elapsed;
    private bool _renderedProtection;

    internal event Action? EndRequested;
    internal event Action? SelectCueRequested;
    internal event Action<EncounterStyle>? PositionChanged;
    internal event Action<CampusThreeCharacterEncounter>? ThreeCharacterEncounterStarted;
    internal CampusEncounterSession Session
    {
        get;
        private init;
    } = null!;

    internal static EncounterScreen Build(
        CampusEncounterActors actors,
        CampusScreen.EncounterAppearances appearances,
        Control backdrop,
        BuildContext context)
    {
        var initiator = actors.Initiator;
        var recipient = actors.Recipient;
        var session = context.Session;
        var request = session.Request;
        var game = GameSession.Instance;
        var initiatorAppearance = new ParticipantAppearance(game, request.InitiatorSeat, initiator.CharacterId);
        var recipientAppearance = new ParticipantAppearance(game, request.RecipientSeat, recipient.CharacterId);
        EncounterMotion? motion = null;
        Texture2D endButtonTexture;
        GameCameraPose camera;
        EncounterLighting lightingState;
        try
        {
            initiator.Liquid.Skin.Clear();
            recipient.Liquid.Skin.Clear();
            endButtonTexture = Assets.Instance.Texture("sph_99_00_00.tga") ??
                throw new InvalidDataException("The original End button artwork is missing.");
            // Native original slot zero is the context player, unless flag 0x80000
            // reverses the initial ordering. Role swaps do not change this identity.
            bool initiatorFirst = session.OriginalFirstIsInitiator(actors.PlayerSeat);
            lightingState = new EncounterLighting(context.Period, initiatorFirst);
            var footwear = OriginalCampusAvatarTables.FootwearInRoom(request.EncounterRoom);
            motion = EncounterMotion.Build(
                new(initiator, appearances.Initiator, footwear, lightingState.InitiatorBinding)
                {
                    InitializeAppearance = initiatorAppearance.Initialize,
                    AppearanceLoaded = initiatorAppearance.Loaded
                },
                new(recipient, appearances.Recipient, footwear, lightingState.RecipientBinding)
                {
                    InitializeAppearance = recipientAppearance.Initialize,
                    AppearanceLoaded = recipientAppearance.Loaded
                },
                new(session.PlaybackRoles, request.Route));
            if (session.PairMode == (int)EncounterPairMode.Mixed)
                session.Condom = game.Modules?.EncounterProtection(session.DefaultProtection) ?? session.Condom;

            motion.SetProtection(session.Condom);
            FormattableString cameraName = $"cam_intro_{motion.IntroMotionSlot:00}.icf";
            string member = FormattableString.Invariant(cameraName);
            camera = LoadCamera(member) ?? throw new FileNotFoundException($"The original encounter camera '{member}' is missing.", member);
        }
        catch
        {
            initiatorAppearance.Dispose();
            recipientAppearance.Dispose();
            motion?.Initiator.Free();
            motion?.Recipient.Free();
            backdrop.Free();
            throw;
        }

        var screen = new EncounterScreen
        {
            Name = "EncounterScreen",
            _motion = motion,
            _styles = context.Styles,
            _request = request,
            _playerSeat = actors.PlayerSeat,
            _renderedProtection = session.Condom,
            Session = session,
            _male = initiator.Gender == 0 ? motion.Initiator : recipient.Gender == 0 ? motion.Recipient : null,
            _liquidMember = initiator.Gender == 1 ? initiator : recipient,
            _lighting = lightingState,
        };
        screen.TreeExiting += CloseAppearance;
        screen.AddModels(camera, backdrop);
        screen.ApplyBodyVisibility();
        var prop = OriginalEncounterCatalog.IntroProp(request.EncounterRoom, motion.IntroMotionSlot, Assets.Instance.ReadMember);
        screen.SetProp(prop);
        screen.AddEndButton(endButtonTexture);
        screen.AddEncounterControls(context.Styles);
        screen.AddEncounterSubtitles();
        screen.InitializeEncounterAudio(initiator, recipient);
        screen.InitializeEncounterFeedback(initiator, recipient);
        screen.InitializePreferenceHearts();
        screen.RotateLighting();
        screen.SynchronizeEncounterAi();

        return screen;

        void CloseAppearance()
        {
            game.Modules?.EndRenderedEncounter(session);
            initiatorAppearance.Dispose();
            recipientAppearance.Dispose();
        }
    }

    private sealed class ParticipantAppearance(GameSession game, int seat, Guid character)
    {
        private bool _initialized;

        internal CharacterAppearanceState Initialize(CharacterAppearanceState appearance)
        {
            _initialized = true;

            return game.BeginModuleHighDetail(seat, character, appearance);
        }

        internal void Loaded()
        {
            game.ModuleHighDetailLoaded(seat, character);
        }

        internal void Dispose()
        {
            if (_initialized)
                game.EndModuleHighDetail(seat, character);

            _initialized = false;
        }
    }

    internal CampusConversation.ParticipantAppearance PartnerAppearanceForDialogue()
    {
        // 4839D0 saves the other participant's clothing, skin coverage and mouth overlay for the dialogue rebuild.
        bool initiator = _request.InitiatorSeat != _playerSeat;
        var outfit = _motion.ParticipantOutfit(initiator);

        return new(initiator ? _request.InitiatorSeat : _request.RecipientSeat, (ClothingPreviewState)outfit.BodyVariant, outfit.HideSkirt, _motion.ParticipantLiquid(initiator));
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
        if (Assets.Instance.ReadMember("jg2p09_01_00", member) is not { } bytes)
            return null;

        var preset = CharacterConversationCamera.ReadEncounter(bytes, member);
        // 0x5B41E0 composes the local Z dolly, yaw/pitch/roll and scene anchor.
        return new(new(preset.Pitch, preset.Yaw, preset.Roll), new(preset.AnchorX, preset.AnchorY, preset.AnchorZ), preset.Distance, Mathf.RadToDeg(preset.Fov));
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
        _lightingPass = CharacterShadows.CreateLight();
        viewport.AddChild(new CharacterDrawOrder { DirectionalShadowLight = _lightingPass });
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
        var environment = CharacterDrawOrder.CreateDisplayEnvironment();
        environment.BackgroundMode = Godot.Environment.BGMode.Canvas;
        environment.BackgroundCanvasMaxLayer = BackgroundCanvasLayer;
        viewport.AddChild(new WorldEnvironment { Environment = environment });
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
        // Both actors use the same shadow light and caster layer in this viewport.
        _camera.AddToGroup(CharacterShadows.SharedShadowCameraGroup);
        viewport.AddChild(_camera);
        CharacterDrawOrder.EncodeBackdrop(_camera);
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
        if (group == "additional" && settingKey == GameSettings.SubtitlesEnabledKey && !GameSettings.Instance.SubtitlesEnabled)
            _subtitles.Clear();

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
        ApplyModuleWardrobe();
        if (_renderedProtection != Session.Condom)
        {
            _renderedProtection = Session.Condom;
            _motion.SetProtection(_renderedProtection);
        }

        TickEncounterAudio(delta);
        TickEncounterEffects();
        TickPreferenceHearts(delta);
        if (Session.Ending || _paused)
        {
            TickEncounterFaces(delta);
            if (!Session.Ending)
            {
                TickEncounterQueuedAudio();
            }

            return;
        }

        if (!Session.Finishing && PublicReactionStopsEncounter?.Invoke(delta) == true)
        {
            RequestEnd();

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
        UpdateEndingSequence(delta);
        TickEncounterQueuedAudio();
        if (!Session.Ending && GameSession.Instance.StartRenderedEncounter(Session, ApplyModuleRoleSwap))
            SynchronizeEncounterAi();

        if (_appliedInputMode != EncounterInputMode.Manual)
            TickEncounterAi(Time.GetTicksMsec() / AiMillisecondsPerSecond);
    }

    private void ApplyModuleRoleSwap()
    {
        TrySwapRoles();
    }

    private void ApplyModuleWardrobe()
    {
        if (GameSession.Instance.Modules is not { } modules)
            return;

        Apply(_request.InitiatorSeat, initiator: true);
        Apply(_request.RecipientSeat, initiator: false);

        void Apply(int seat, bool initiator)
        {
            if (modules.TakeHighDetailWardrobe(seat) is not { } change)
                return;

            try
            {
                _motion.ApplyModuleWardrobe(initiator, change);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                // Role.ChangeOutfit keeps the previous rig when the requested asset cannot be prepared.
            }
        }
    }

    private bool TrySwapRoles()
    {
        if (!Session.CanSwapRenderedRoles(_style))
            return false;

        if (_style is { } style)
            return ChangePosition(style, !Session.RequestedRoleSwap, checkAvailability: false);

        if (!Session.TrySwapRenderedIntroRoles(roles => _motion.SwapIntro(_request.Route, roles), RefreshSwapPresentation))
            return false;

        ApplyBodyVisibility();
        RefreshPreferenceHearts();

        return true;

        void RefreshSwapPresentation()
        {
            _elapsed = 0;
            if (LoadCamera(FormattableString.Invariant($"cam_intro_{_motion.IntroMotionSlot:00}.icf")) is { } camera)
            {
                _resetCamera = camera;
                if (GameSettings.Instance.GetValue("system", "auto_reset_camera").AsBool())
                    ApplyCamera(camera);
            }

            RefreshProp();
        }
    }

    private bool CanChangePosition(EncounterStyle style)
    {
        return PositionControlsAvailable() && Session.CanSelectPosition(style);
    }

    private bool PositionControlsAvailable()
    {
        return Session.CanChangeRenderedPosition();
    }

    private bool ChangePosition(EncounterStyle style, bool swapped, bool checkAvailability)
    {
        GameCameraPose? camera = null;
        int[] sequence = [];
        var previousStyle = _style;
        var command = new EncounterPositionCommand(style, previousStyle, swapped, checkAvailability);
        var playback = new EncounterPositionPlayback(LoadMotion, CancelOutsideFinishEffect, PresentPosition, ReportLoadFailure)
        {
            ResolveModulePosition = ResolveModulePosition
        };
        var result = Session.ChangeRenderedPosition(command, playback);
        if (result == EncounterPositionResult.Refused)
            RequestEnd();

        if (result != EncounterPositionResult.Changed)
            return false;

        if (sequence.Length > 0)
            BeginEndingSequence(sequence);
        else
            RefreshPlayerEndButton();

        RefreshPreferenceHearts();
        EncounterAudioPositionChanged(previousStyle, _style!);
        PositionChanged?.Invoke(_style!);

        return true;

        EncounterPositionCommand ResolveModulePosition(EncounterPositionCommand proposed)
        {
            return GameSession.Instance.ResolveModuleEncounterPosition(Session, proposed, _styles);
        }

        Exception? LoadMotion(EncounterStyle selected, EncounterPlaybackRoles roles)
        {
            try
            {
                camera = LoadCamera($"cam_{selected.Stem}.icf");
                sequence = selected.Category >= (int)EncounterStyleCategory.CaressClimax
                    ? OriginalEncounterCatalog.LoadMotionSlots("【絶頂】", Assets.Instance.ReadMember) : [];
                int? slot = sequence.Length > 0 ? sequence[0] : null;
                _motion.StartPosition(
                    selected,
                    slot,
                    new EncounterMotion.PositionPlayback(roles, InitiatorExperienced: Session.Initiator.Experienced, RecipientExperienced: Session.Recipient.Experienced)
                    {
                        PlaceActors = PlaceActors
                    });

                return null;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                return error;
            }

            void PlaceActors()
            {
                var basis = new Basis(Vector3.Up, Mathf.DegToRad(selected.YawDegrees));
                _stage.Transform = new Transform3D(basis, selected.Placement);
                _stage.ForceUpdateTransform();
            }
        }

        void ReportLoadFailure(EncounterStyle selected, Exception failure)
        {
            GD.PushWarning($"Could not load encounter position '{selected.Stem}'. {failure.Message}");
        }

        void PresentPosition(EncounterStyle selected)
        {
            _style = selected;
            _elapsed = 0;
            ResetLoopVariation();
            _motion.Sample(0);
            ApplyBodyVisibility();
            if (camera is { } pose)
            {
                _resetCamera = pose;
                if (GameSettings.Instance.GetValue("system", "auto_reset_camera").AsBool())
                    ApplyCamera(pose);
            }

            string? prop = OriginalEncounterCatalog.StyleProp(_request.EncounterRoom, selected.Prop, Assets.Instance.ReadMember);
            SetProp(prop);
        }
    }

    private bool TryWardrobe(EncounterWardrobeControl wardrobeCommand)
    {
        var wardrobeState = _motion.WardrobeState(wardrobeCommand);
        if (!Session.CanApplyWardrobe(wardrobeState.Visible, wardrobeState.Enabled))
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
        using var originalArt = art.GetImage();
        using var disabledArt = (Image)originalArt.Duplicate();
        disabledArt.AdjustBcs(1f, 1f, 0f);

        float buttonY = FrameSize.Y - EndButtonInset - art.GetHeight();
        _endButton = new TextureButton
        {
            Name = "End",
            AccessibilityName = "End",
            TextureNormal = art,
            TextureDisabled = ImageTexture.CreateFromImage(disabledArt),
            Position = new Vector2(EndButtonInset, buttonY),
        };
        AddChild(_endButton);
        _endButton.Pressed += EndFromPlayer;
        RefreshPlayerEndButton();

        void EndFromPlayer()
        {
            if (!Session.InterruptionPending && _encounterInterruptionOverlay is null && !PlayerExitDisabled())
                RequestEnd();
        }
    }

    private bool PlayerExitDisabled()
    {
        // 496310 unlocks End at the outside-finish handoff. 496910 unlocks it after ordinary completion.
        return Session.Finishing
            || (!OutsideFinishEffectActive && Session.EndingPhase == EncounterEndingPhase.Completion && _style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
            || CurrentEncounterInputMode() == EncounterInputMode.AiExitLocked;
    }

    private void RefreshPlayerEndButton()
    {
        SetEncounterButtonEnabled(_endButton, !PlayerExitDisabled());
    }

    private void RequestEnd()
    {
        if (!Session.TryRequestEnd())
            return;

        _encounterAi = null;
        StopEncounterAudio();
        GameSession.Instance.EndRenderedEncounter(Session);
        EndRequested?.Invoke();
    }

}
