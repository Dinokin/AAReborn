using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Rooms;
using AAReborn.Settings;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Campus.Dialogue;
using Godot;
using CharacterDrawOrder = AAReborn.Rendering.Characters.Shared.Materials.CharacterDrawOrder;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen : Control
{
    private const float CameraFarDistance = 200;
    private const float BackgroundBarHeightRatio = 96f / 720;
    private const float BackgroundBlueChannel = 25f / 255;
    private const float BackgroundDimOpacity = 0.6f;

    private static readonly Vector2I FrameSize = new(1280, 720);

    private readonly Queue<PendingAction> _pendingActions = new();
    private CampusEncounterActors _actors = null!;
    private Action? _afterWardrobe;
    private Control _background = null!;
    private Camera3D _camera = null!;
    private GameCameraPose _cameraPose;
    private Button _endButton = null!;
    private GameSession.HighDetailPreview _initiatorAppearance = null!;
    private UiLayout.ControlInsets _insets;
    private EncounterMotion _motion = null!;
    private int _playerSeat;
    private Node3D? _prop;
    private string? _propMember;
    private GameSession.HighDetailPreview _recipientAppearance = null!;
    private Action? _refreshWardrobe;
    private GameCameraPose _resetCamera;
    private Control _roomBackdrop = null!;
    private Node3D _stage = null!;
    private EncounterStyle? _style;
    private IReadOnlyList<EncounterStyle> _styles = [];
    private int? _wardrobeDraw;

    internal Func<double, bool>? PublicReactionStopsEncounter { get; set; }

    internal CampusEncounterSession Session { get; private init; } = null!;

    private bool WardrobePending => _pendingActions.Count != 0 || _wardrobeDraw.HasValue;

    internal event Action? EndRequested;
    internal event Action? SelectCueRequested;
    internal event Action? IntroRolesSwapped;
    internal event Action<EncounterStyle>? PositionChanged;
    internal event Action<CampusThreeCharacterEncounter>? ThreeCharacterEncounterStarted;

    private static EncounterScreen PrepareViewport(CampusEncounterSession session)
    {
        var screen = new EncounterScreen
        {
            Name = "EncounterScreen",
            Size = FrameSize,
            Session = session
        };

        screen.CreateViewport();

        return screen;
    }

    internal static async ValueTask<EncounterScreen> BuildAsync(CampusEncounterActors actors, CampusScreen.EncounterAppearances appearances, Control backdrop, BuildContext context)
    {
        RosterMember initiator = actors.Initiator;
        RosterMember recipient = actors.Recipient;
        CampusEncounterSession session = context.Session;
        CampusEncounterRequest request = session.Request;
        GameSession game = GameSession.Instance;
        var initiatorAppearance = new GameSession.HighDetailPreview(request.InitiatorSeat, initiator.CharacterId);
        var recipientAppearance = new GameSession.HighDetailPreview(request.RecipientSeat, recipient.CharacterId);
        EncounterMotion? motion = null;
        GameCameraPose camera;
        EncounterLighting lightingState;

        try
        {
            initiator.Liquid.Skin.Clear();
            recipient.Liquid.Skin.Clear();
            // Native original slot zero is the context player, unless flag 0x80000
            // reverses the initial ordering. Role swaps do not change this identity.
            bool initiatorFirst = session.OriginalFirstIsInitiator(actors.PlayerSeat);
            lightingState = new EncounterLighting(context.Period, initiatorFirst);
            CampusFootwearMode footwear = OriginalCampusFootwear.ForRoom(request.EncounterRoom);

            motion = await EncounterMotion.BuildAsync(new EncounterMotion.ParticipantModel(initiator, appearances.Initiator, footwear, lightingState.InitiatorBinding)
            {
                InitializeAppearance = initiatorAppearance.Initialize,
                AppearanceLoaded = initiatorAppearance.Loaded
            }, new EncounterMotion.ParticipantModel(recipient, appearances.Recipient, footwear, lightingState.RecipientBinding)
            {
                InitializeAppearance = recipientAppearance.Initialize,
                AppearanceLoaded = recipientAppearance.Loaded
            }, new EncounterMotion.IntroSetup(session.PlaybackRoles, request.UsesForcedIntro(actors.PlayerSeat))
            {
                Models = context.PreparedModels
            });

            if (context.PreparedModels?.Pending is not null && !game.Social.IsCurrentEncounter(session))
                throw new OperationCanceledException();

            motion.SetProtection(session.Condom);
            FormattableString cameraName = $"cam_intro_{motion.IntroMotionSlot:00}.icf";
            string member = FormattableString.Invariant(cameraName);
            camera = LoadCamera(member) ?? throw new FileNotFoundException($"The original encounter camera '{member}' is missing.", member);
        }
        catch
        {
            initiatorAppearance.End();
            recipientAppearance.End();
            motion?.Initiator.Free();
            motion?.Recipient.Free();
            backdrop.Free();

            throw;
        }

        EncounterScreen screen = context.PreparedViewport ?? PrepareViewport(session);
        screen._initiatorAppearance = initiatorAppearance;
        screen._recipientAppearance = recipientAppearance;
        screen._motion = motion;
        screen._styles = context.Styles;
        screen._playerSeat = actors.PlayerSeat;
        screen._actors = actors;
        screen._lighting = lightingState;
        screen.AddModels(camera, backdrop);

        try
        {
            screen.ApplyBodyVisibility();
            string? prop = OriginalEncounterProps.IntroProp(request.EncounterRoom, motion.IntroMotionSlot, Assets.Instance.ReadMember);
            screen.SetProp(prop);
            screen._insets = UiLayout.GameplayInsets(game.GetWindow());
            screen.AddEndButton();
            screen.AddEncounterControls(context.Styles);
            screen.AddEncounterSubtitles();

            if (context.PreparedViewport is null)
                screen.SetEncounterVoices(actors, LoadEncounterVoices());

            screen.InitializeEncounterAudio();
            screen.InitializeEncounterFeedback(initiator, recipient);
            screen.InitializePreferenceHearts();
            screen.RotateLighting();
            screen.SynchronizeEncounterAi();
            screen.TreeExiting += CloseAppearance;
        }
        catch
        {
            // Setup can fail before the screen enters the tree. The caller owns a prepared viewport.
            motion.CancelWardrobe();
            initiatorAppearance.End();
            recipientAppearance.End();

            if (context.PreparedViewport is null)
                screen.Free();

            throw;
        }

        return screen;

        void CloseAppearance()
        {
            motion.CancelWardrobe();
            game.Modules?.EndRenderedEncounter(session);
            initiatorAppearance.End();
            recipientAppearance.End();
        }
    }

    internal void StopForDialogue()
    {
        SetProcess(false);
        GameSettings.Instance.ValueChanged -= ApplyLiveSettings;
    }

    internal CharacterModel.PreparedEncounterModels? PlayerModels()
    {
        if (Session.Request.InitiatorSeat == _playerSeat)
            return _motion.TakeDialogueModels(true);

        return Session.Request.RecipientSeat == _playerSeat ? _motion.TakeDialogueModels(false) : null;
    }

    internal CharacterModel.PreparedEncounterModels? PartnerModelsForDialogue() => _motion.TakeDialogueModels(Session.Request.InitiatorSeat != _playerSeat);

    internal CampusConversation.ParticipantAppearance PartnerAppearanceForDialogue()
    {
        // 4839D0 saves the other participant's clothing, skin coverage and mouth overlay for the dialogue rebuild.
        bool initiator = Session.Request.InitiatorSeat != _playerSeat;
        CharacterModel.EncounterOutfit outfit = _motion.ParticipantOutfit(initiator);

        return new CampusConversation.ParticipantAppearance(initiator ? Session.Request.InitiatorSeat : Session.Request.RecipientSeat, (ClothingPreviewState)outfit.BodyVariant, outfit.HideSkirt, _motion.ParticipantLiquid(initiator));
    }

    private static void AddBackgroundPresentation(Control background)
    {
        // 43B5F0 enters view state3 through 4F16D0; 4F1850 draws these
        // background masks and tint before the detailed encounter actors.
        var top = new ColorRect
        {
            Name = "BackgroundTopBar",
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore
        };

        var bottom = new ColorRect
        {
            Name = "BackgroundBottomBar",
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore
        };

        var dim = new ColorRect
        {
            Name = "BackgroundDim",
            Color = new Color(0, 0, BackgroundBlueChannel, BackgroundDimOpacity),
            MouseFilter = MouseFilterEnum.Ignore
        };

        background.AddChild(top);
        background.AddChild(bottom);
        background.AddChild(dim);
        top.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        top.SetAnchor(Side.Bottom, BackgroundBarHeightRatio, true);
        bottom.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        bottom.SetAnchor(Side.Top, 1 - BackgroundBarHeightRatio, true);
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private static GameCameraPose? LoadCamera(string member)
    {
        if (Assets.Instance.ReadMember("jg2p09_01_00", member) is not { } bytes)
            return null;

        var preset = IcfCamera.ReadEncounter(bytes, member);

        // 0x5B41E0 composes the local Z dolly, yaw/pitch/roll and scene anchor.
        return new GameCameraPose(new Vector3(preset.Pitch, preset.Yaw, preset.Roll), new Vector3(preset.AnchorX, preset.AnchorY, preset.AnchorZ), preset.Distance, Mathf.RadToDeg(preset.Fov));
    }

    private void AddModels(GameCameraPose camera, Control backdrop)
    {
        _roomBackdrop = backdrop;
        Control clip = RoomBackdrop.AddBackdropClip(_background);
        _background.MoveChild(clip, 0);
        clip.AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        ColorRect top = _background.GetNode<ColorRect>("BackgroundTopBar");
        top.Resized += ClipRoom;
        ClipRoom();
        _stage.AddChild(_motion.Initiator);
        _stage.AddChild(_motion.Recipient);
        _resetCamera = camera;
        ApplyCamera(camera);
        _lighting.Source.Changed += ApplyShadowLight;
        ApplyShadowLight();

        void ClipRoom()
        {
            // The bottom bar can leave an uncovered last row when its origin snaps upward.
            if (top.Visible)
                RoomBackdrop.ClipBackdrop(_roomBackdrop, top.Size.Y);
        }
    }

    private void CreateViewport()
    {
        var viewport = new SubViewport
        {
            Name = "EncounterViewport",
            Size = FrameSize,
            OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible
        };

        _lightingPass = CharacterShadows.CreateLight();

        OrderedCharacterMesh.InViewport(viewport).Outlines = new OrderedCharacterMesh.OutlineOrder();

        viewport.AddChild(new CharacterDrawOrder
        {
            DirectionalShadowLight = _lightingPass,
            HasOtherLightReceivers = () => _prop is not null,
            ReadsScreen = () => _motion.TranslucentBody
        });

        // Sample the canvas in display RGB before additive meshes blend. BG_CANVAS
        // linearizes it and would require a second full-screen pass to undo that.
        var backdrop = new EncounterBackgroundViewport
        {
            Name = "EncounterBackgroundViewport",
            Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once
        };

        // Keep these as siblings so the live campus draws before the background snapshot.
        AddChild(backdrop);
        AddChild(viewport);

        var background = new Control
        {
            Name = "EncounterBackground",
            Size = FrameSize,
            MouseFilter = MouseFilterEnum.Ignore
        };

        _background = background;
        backdrop.AddChild(background);
        AddBackgroundPresentation(background);
        viewport.SizeChanged += ResizeBackground;
        Resized += ResizeBackground;
        ResizeBackground();

        viewport.AddChild(new WorldEnvironment
        {
            Environment = CharacterDisplayEnvironment.Create()
        });

        _stage = new Node3D
        {
            Name = "Stage"
        };

        viewport.AddChild(_stage);

        _camera = new Camera3D
        {
            Name = "EncounterCamera",
            Current = true,
            KeepAspect = Camera3D.KeepAspectEnum.Height,
            Far = CameraFarDistance
        };

        // Both actors use the same shadow light and caster layer in this viewport.
        _camera.AddToGroup(CharacterShadows.SharedShadowCameraGroup);
        viewport.AddChild(_camera);

        backdrop.Composite.SetShaderParameter("backdrop", backdrop.GetTexture());
        CharacterDisplayEnvironment.AddBackdrop(_camera, backdrop.Composite);
        viewport.AddChild(_lightingPass);

        var viewportTexture = new TextureRect
        {
            Name = "Models",
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = viewport.GetTexture()
        };

        AddChild(viewportTexture);
        viewportTexture.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        ViewportResolution.FitWindow(viewport, null, this, ApplyGsr);
        Resized += RefreshCameraMarker;

        void ApplyGsr(bool enabled)
        {
            viewportTexture.Material = enabled
                ? new ShaderMaterial
                {
                    Shader = GD.Load<Shader>("res://game/shaders/ui/encounter_upscale.gdshader")
                }
                : null;
        }

        void ResizeBackground()
        {
            Vector2 canvasSize = Size;
            background.Size = canvasSize;
            SubViewport.UpdateMode mode = backdrop.RenderTargetUpdateMode;

            if (mode == SubViewport.UpdateMode.Disabled)
                return;

            Vector2I pixels = viewport.Size;
            backdrop.Size = pixels;
            // The lower bar starts at a snapped Control origin. Its opposite edge remains fractional.
            float bottom = Mathf.Floor(canvasSize.Y * (1 - BackgroundBarHeightRatio) + 0.5f) / canvasSize.Y;
            backdrop.Composite.SetShaderParameter("room_band", new Vector2(BackgroundBarHeightRatio, bottom));
            backdrop.GlobalCanvasTransform = Transform2D.Identity.Scaled(pixels / canvasSize);

            // Godot retains Once on the node after the rendering server consumes the draw.
            if (mode == SubViewport.UpdateMode.Once)
                backdrop.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
    }

    public override void _Ready()
    {
        _motion.Sample(0);

        _motion.PreloadWardrobe();

        GameSettings.Instance.ValueChanged += ApplyLiveSettings;
    }

    public override void _ExitTree()
    {
        foreach (EncounterSpeaker speaker in _encounterSpeakers)
            DiscardPreparedEncounterVoices(speaker);

        GameSettings.Instance.ValueChanged -= ApplyLiveSettings;
        // 483F70 unloads the actor rigs through 514810, which clears their hit effects.
        _actors.Initiator.Liquid.Clear();
        _actors.Recipient.Liquid.Clear();
        _lighting.Source.Changed -= ApplyShadowLight;
    }

    private void ApplyLiveSettings(string group, string settingKey)
    {
        if (GameSettings.IsShadowSetting(group, settingKey))
        {
            ApplyShadowLight();

            return;
        }

        if (group == "additional" && settingKey == GameSettings.SubtitlesEnabledKey && !GameSettings.Instance.SubtitlesEnabled)
            _subtitles.Clear();

        if (group == "sound")
        {
            foreach (EncounterSpeaker speaker in _encounterSpeakers)
                ApplyEncounterVoiceVolume(speaker);

            ApplyEncounterEffectVolumes();

            return;
        }

        if (group != "system")
            return;

        switch (settingKey)
        {
            case "show_current_character":
            case "show_partner":
                ApplyBodyVisibility();

                break;
            case "show_3d_objects":
                RefreshProp();

                break;
            case "boy_transparency_enabled":
                _motion.ApplyDisplaySettings();

                break;
            case "boy_opacity":
            case "boy_red":
            case "boy_green":
            case "boy_blue":
                _motion.ApplyBodyTint();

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
        if (!Session.Ending && !IsInterruptionActive)
            CollectModuleWardrobe();

        if (WardrobePending)
            ProcessWardrobe();

        if (IsInterruptionActive)
        {
            HideSpeedHint();

            return;
        }

        TickPositionChoicesReveal(delta);
        SynchronizeEncounterAi();
        RefreshSpeedHint();
        TickEncounterAudio();
        TickPreferenceHearts(delta);

        if (Session.Ending || _paused)
        {
            TickEncounterFaces(delta);

            if (!Session.Ending)
                TickEncounterQueuedAudio();

            return;
        }

        if (!Session.Finishing && PublicReactionStopsEncounter?.Invoke(delta) == true)
        {
            RequestEnd();

            return;
        }

        AdvanceMotion(delta);
        TickEncounterFaces(delta);
        TickOutsideFinishEffect(delta);
        UpdateEndingSequence(delta);
        TickEncounterQueuedAudio();

        if (!Session.Ending && !Session.RenderedStarted && GameSession.Instance.StartRenderedEncounter(Session, ApplyModuleRoleSwap))
            SynchronizeEncounterAi();

        if (Session.AppliedInputMode != EncounterInputMode.Manual && Session.TickAi(Time.GetTicksMsec() / AiMillisecondsPerSecond, _clock.Speed, OutsideShotsPending, _aiCommands!) is { } speed)
            _clock.Speed = speed;
    }

    private void ApplyModuleRoleSwap()
    {
        TrySwapRoles();
    }

    private void CollectModuleWardrobe()
    {
        Apply(_initiatorAppearance, true);
        Apply(_recipientAppearance, false);

        void Apply(GameSession.HighDetailPreview appearance, bool initiator)
        {
            if (appearance.TakeWardrobe() is not { } change)
                return;

            _pendingActions.Enqueue(new PendingAction(ActionKind.Wardrobe, new EncounterMotion.WardrobeRequest(initiator, null, change)));
        }
    }

    private bool TrySwapRoles()
    {
        if (!Session.CanSwapRenderedRoles(_style))
            return false;

        if (WardrobePending)
        {
            _pendingActions.Enqueue(new PendingAction(ActionKind.Swap));

            return true;
        }

        return ApplyRoleSwap();
    }

    private bool ApplyRoleSwap()
    {
        if (_style is { } style)
            return ChangePosition(style, !Session.RequestedRoleSwap, false);

        bool forcedIntro = Session.Request.UsesForcedIntro(_playerSeat);

        if (!Session.TrySwapRenderedIntroRoles(roles => _motion.SwapIntro(forcedIntro, roles), RefreshSwapPresentation))
            return false;

        ApplyBodyVisibility();
        RefreshPreferenceHearts();
        IntroRolesSwapped?.Invoke();
        RefreshPreload();

        return true;

        void RefreshSwapPresentation()
        {
            _clock.Elapsed = 0;

            if (LoadCamera(FormattableString.Invariant($"cam_intro_{_motion.IntroMotionSlot:00}.icf")) is { } camera)
            {
                _resetCamera = camera;

                if (GameSettings.Instance.GetValue("system", "auto_reset_camera").AsBool())
                    ApplyCamera(camera);
            }

            RefreshProp();
        }
    }

    private void RequestPosition(EncounterStyle style, bool automatic = false)
    {
        if (WardrobePending || WaitingForPositionBodies(style))
        {
            _pendingActions.Enqueue(new PendingAction(ActionKind.Position, Position: style, Automatic: automatic));

            return;
        }

        ApplyPosition(style, automatic);
    }

    private bool WaitingForPositionBodies(EncounterStyle style) => Session.CanChangeRenderedPosition() && Session.CanSelectPosition(style) && !_motion.PreparePositionBodies(style, Session.PlanPositionRoles(style, Session.RequestedRoleSwap));

    private void ApplyPosition(EncounterStyle style, bool automatic)
    {
        // DEVIATION: a failed position change must not schedule clothing changes for the rejected pose.
        if (ChangePosition(style, Session.RequestedRoleSwap, true) && automatic)
            Session.AiPositionApplied(_aiCommands!);
    }

    private bool ChangePosition(EncounterStyle style, bool swapped, bool checkAvailability)
    {
        GameCameraPose? camera = null;
        int[] sequence = [];
        EncounterStyle? previousStyle = _style;
        var command = new EncounterPositionCommand(style, previousStyle, swapped, checkAvailability);

        var playback = new EncounterPositionPlayback(LoadMotion, CancelOutsideFinishEffect, PresentPosition, ReportLoadFailure)
        {
            ResolveModulePosition = ResolveModulePosition
        };

        EncounterPositionResult result = Session.ChangeRenderedPosition(command, playback);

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
        RefreshPreload();

        return true;

        EncounterPositionCommand ResolveModulePosition(EncounterPositionCommand proposed) => GameSession.Instance.ResolveModuleEncounterPosition(Session, proposed, _styles);

        Exception? LoadMotion(EncounterStyle selected, EncounterPlaybackRoles roles)
        {
            try
            {
                camera = LoadCamera($"cam_{selected.Stem}.icf");
                sequence = selected.Category >= (int)EncounterStyleCategory.CaressClimax ? OriginalEncounterMotion.LoadMotionSlots(EncounterMotionSection.Climax, Assets.Instance.ReadMember) : [];
                int? slot = sequence.Length > 0 ? sequence[0] : null;

                _motion.StartPosition(selected, slot, new EncounterMotion.PositionPlayback(roles, InitiatorExperienced: Session.Initiator.Experienced, RecipientExperienced: Session.Recipient.Experienced)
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
            Assets.Log?.Warn($"Could not load encounter position '{selected.Stem}'. {failure.Message}");
        }

        void PresentPosition(EncounterStyle selected)
        {
            _style = selected;
            _clock.Elapsed = 0;
            _clock.ResetVariation();
            _motion.Sample(0);
            ApplyBodyVisibility();

            if (camera is { } pose)
            {
                _resetCamera = pose;

                if (GameSettings.Instance.GetValue("system", "auto_reset_camera").AsBool())
                    ApplyCamera(pose);
            }

            string? prop = OriginalEncounterProps.StyleProp(Session.Request.EncounterRoom, selected.Prop, Assets.Instance.ReadMember);
            SetProp(prop);
        }
    }

    private void RefreshPreload()
    {
        if (_pendingActions.TryPeek(out PendingAction next))
        {
            if (next.Kind == ActionKind.Wardrobe && next.Wardrobe.Control is EncounterWardrobeControl.Outfit or EncounterWardrobeControl.PartnerOutfit)
                _motion.PreloadOutfit(next.Wardrobe.Initiator);
        }
        else if (!Session.Ending && !IsInterruptionActive)
        {
            _motion.PreloadWardrobe();
        }
    }

    private bool TryWardrobe(EncounterWardrobeControl wardrobeCommand, bool automatic = false)
    {
        if (IsInterruptionActive || !Session.CanApplyWardrobe(_motion.IsWardrobeControlVisible(wardrobeCommand)))
            return false;

        _pendingActions.Enqueue(new PendingAction(ActionKind.Wardrobe, _motion.CaptureWardrobe(wardrobeCommand), Automatic: automatic));

        return true;
    }

    private void ProcessWardrobe()
    {
        // A process tick can run without a draw. Keep the last change visible before a swap or fade.
        if (_wardrobeDraw is { } frame)
        {
            if (Engine.GetFramesDrawn() == frame && IsVisibleInTree() && GetWindow().Mode != Window.ModeEnum.Minimized)
                return;

            _wardrobeDraw = null;
        }

        while (_pendingActions.TryPeek(out PendingAction action))
        {
            if (action.Automatic && !UsesEncounterAi)
            {
                _pendingActions.Dequeue();

                continue;
            }

            switch (action.Kind)
            {
                case ActionKind.Swap:
                    _pendingActions.Dequeue();

                    if (Session.CanSwapRenderedRoles(_style))
                        ApplyRoleSwap();

                    break;
                case ActionKind.Position:
                    if (WaitingForPositionBodies(action.Position!))
                        return;

                    _pendingActions.Dequeue();
                    ApplyPosition(action.Position!, action.Automatic);

                    break;
                case ActionKind.Wardrobe:
                    try
                    {
                        if (!_motion.TryChangeWardrobe(action.Wardrobe))
                            return;
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
                    {
                        _pendingActions.Dequeue();

                        if (action.Wardrobe.Control.HasValue)
                            Assets.Log?.Warn($"Could not load encounter wardrobe variation. {error.Message}");

                        RefreshPreload();

                        continue;
                    }

                    _pendingActions.Dequeue();
                    _refreshWardrobe?.Invoke();
                    RefreshPreload();

                    if (action.Wardrobe.Control == EncounterWardrobeControl.MaleDisplay || _motion.ParticipantVisible(action.Wardrobe.Initiator))
                    {
                        _wardrobeDraw = Engine.GetFramesDrawn();

                        return;
                    }

                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(action));
            }
        }

        if (_afterWardrobe is { } finish)
        {
            _afterWardrobe = null;
            finish();
        }
    }

    private void FinishAfterWardrobe(Action finish)
    {
        CollectModuleWardrobe();

        if (WardrobePending)
            _afterWardrobe = finish;
        else
            finish();
    }

    private void ApplyCamera(GameCameraPose pose)
    {
        _cameraPose = pose;
        var basis = Basis.FromEuler(pose.Angles);
        Vector3 origin = pose.Target + basis.Z * pose.Dolly;
        _camera.Transform = new Transform3D(basis, origin);
        _camera.Fov = pose.Fov;
        RefreshCameraMarker();
    }

    private void ApplyBodyVisibility()
    {
        GameSettings settings = GameSettings.Instance;
        bool playerVisible = settings.GetValue("system", "show_current_character").AsBool();
        bool partnerVisible = settings.GetValue("system", "show_partner").AsBool();
        _motion.Initiator.Visible = Session.Request.InitiatorSeat == _playerSeat ? playerVisible : partnerVisible;
        _motion.Recipient.Visible = Session.Request.RecipientSeat == _playerSeat ? playerVisible : partnerVisible;
    }

    private void SetProp(string? member)
    {
        if (!GameSettings.Instance.GetValue("system", "show_3d_objects").AsBool())
            member = null;

        if (member == _propMember)
            return;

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
                _stage.AddChild(prop);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            var message = $"Could not load encounter prop '{member}'. {error.Message}";
            Assets.Log?.Warn(message);
        }
    }

    private void RefreshProp()
    {
        string? member = _style is { } style ? OriginalEncounterProps.StyleProp(Session.Request.EncounterRoom, style.Prop, Assets.Instance.ReadMember) : OriginalEncounterProps.IntroProp(Session.Request.EncounterRoom, _motion.IntroMotionSlot, Assets.Instance.ReadMember);
        SetProp(member);
    }

    private void AddEndButton()
    {
        _endButton = AddIcon(this, "End", "End", "end");
        _endButton.Position = new Vector2(_insets.Left, FrameSize.Y - _insets.Bottom - IconSize);
        UiLayout.Anchor(_endButton, LayoutPreset.BottomLeft);
        _endButton.Pressed += EndFromPlayer;
        RefreshPlayerEndButton();

        void EndFromPlayer()
        {
            if (!IsInterruptionActive && Session.CanPlayerExit(_style))
                RequestEnd();
        }
    }

    private void RefreshPlayerEndButton()
    {
        SetEncounterButtonEnabled(_endButton, Session.CanPlayerExit(_style));
    }

    private void RequestEnd()
    {
        if (!Session.TryRequestEnd())
            return;

        FinishAfterWardrobe(FinishEnd);
    }

    private void FinishEnd()
    {
        _motion.CancelWardrobe();
        StopEncounterAudio();
        GameSession.Instance.EndRenderedEncounter(Session);
        EndRequested?.Invoke();
    }

    internal sealed partial class EncounterBackgroundViewport : SubViewport
    {
        private bool _direct;

        internal ShaderMaterial Composite { get; } = new()
        {
            Shader = GD.Load<Shader>("res://game/shaders/characters/encounter_backdrop.gdshader")
        };

        internal bool SetLiveRoom(TextureRect image, Texture2D? room, bool hasSpeechBubbles)
        {
            bool direct = room is not null && !hasSpeechBubbles && !HasForeground(image);

            if (direct && _direct)
                return true;

            RenderTargetUpdateMode = direct || room is null ? UpdateMode.Once : UpdateMode.WhenParentVisible;

            if (_direct == direct)
                return false;

            _direct = direct;
            Composite.SetShaderParameter("live_room", direct);
            Composite.SetShaderParameter("room_image", direct ? room! : default(Variant));

            if (direct)
            {
                Composite.SetShaderParameter("room_scale", ((ShaderMaterial)image.Material).GetShaderParameter("room_scale"));
                Composite.SetShaderParameter("dim", new Vector4(0, 0, BackgroundBlueChannel, BackgroundDimOpacity));
            }

            return direct;
        }

        private static bool HasForeground(TextureRect image)
        {
            Node layers = image.GetParent();

            for (int index = image.GetIndex() + 1, count = layers.GetChildCount(); index < count; index++)
            {
                if (layers.GetChild(index) is not CampusSpeechBubbles)
                    return true;
            }

            return false;
        }
    }

    private enum ActionKind
    {
        Wardrobe,
        Position,
        Swap
    }

    private readonly record struct PendingAction(ActionKind Kind, EncounterMotion.WardrobeRequest Wardrobe = default, EncounterStyle? Position = null, bool Automatic = false);

    internal sealed record BuildContext(CampusEncounterSession Session, IReadOnlyList<EncounterStyle> Styles, CampusPeriod Period)
    {
        internal EncounterScreen? PreparedViewport { get; init; }
        internal EncounterMotion.PreparedPair? PreparedModels { get; init; }
    }
}