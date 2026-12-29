using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.LowDetail;
using AAReborn.Rendering.Rooms;
using AAReborn.Settings;
using AAReborn.Ui.Menus;
using Godot;
using static AAReborn.Rendering.Rooms.CampusRoomArt;

namespace AAReborn.Ui.Campus;

internal enum CampusCue
{
    Open = 0,
    Confirm = 1,
    Back = 2
}

public partial class CampusScreen : Control
{
    private readonly CampusUi _controls = new();

    // Hold Godot's script registrations across collections between conversations.
    private readonly CSharpScript _conversationScript = GD.Load<CSharpScript>("res://game/scripts/Ui/Campus/Dialogue/CampusConversation.cs");
    private readonly CSharpScript _previewScript = GD.Load<CSharpScript>("res://game/scripts/Rendering/Characters/HighDetail/CharacterPreview.cs");

    private Node3D _actor = null!;
    private CampusAvatar? _avatar;
    private ulong _campusPressAllowedAt;
    private int _currentRoom = (int)CampusRoom.Station;
    private bool _goingHome;
    private RosterScreen? _groupSubject;
    private CampusHud _hud = null!;
    private CampusMap _map = null!;
    private Node? _parkedPlayer;
    private RosterMember _player = null!;
    private CampusPopulation _population = null!;
    private CampusRoomView _room = null!;
    private CampusSimulation _simulation = null!;
    private CampusPlayerActivities _activities => _simulation.Activities;
    private CampusAutonomy? _autonomy => _simulation.Autonomy;

    private ClassData _details => _simulation.Details;
    private CampusPeriodClock _periodClock => _simulation.Clock;
    private CampusSnapshot? _resumeSnapshot => _simulation.Resume;
    private CampusWorld _world => _simulation.World;
    private CampusPlayerTravel Travel => _world.PlayerTravel;
    internal CampusPeriod Period => _periodClock.Period;
    internal bool RestoredSnapshot { get; private set; }

    internal bool RoomAvailable { get; private set; }

    private bool CanAdvanceManualTravel => !AutoPlayer && !RoomProjectionPending && _autonomy?.ManualPlayerFollowingActivity != true;

    private bool CanNavigate => ReadControlAvailability().CanNavigate;

    private bool ForcedTravel => _simulation.ForcedTravel;

    private bool InDoorway => _world?.PlayerTravel.InDoorway == true;

    internal CharacterModel.PreparedEncounterModels? EncounterPlayer { get; private set; }

    internal Button MenuButton => _hud.MenuButton;

    internal event Action? HomeRequested;
    internal event Action<CampusPeriod>? PeriodStarted;
    internal event Action<string>? NoticeRequested;
    internal event Action? RosterRequested;
    internal event Action? StatueRequested;
    internal event Action<CampusCue>? CueRequested;
    internal event Action<IReadOnlyList<CampusEncounterRequest>, CharacterModel.PreparedEncounterModels?>? EncountersRequested;
    internal event Action<CampusEncounterRequest, CampusEncounterInterruptionResult>? EncounterInterruptionResolved;

    internal void Configure(ClassData details, RosterMember player, int? pregnancyExpulsion = null, ClassSaveResume? resume = null)
    {
        _simulation = new CampusSimulation(GameSession.Instance, details, resume);
        _player = player;
        _initialPregnancyExpulsion = pregnancyExpulsion;
    }

    public override void _Ready()
    {
        _room = GetNode<CampusRoomView>("Room");

        if (_initialPregnancyExpulsion is null && Assets.Instance is { InstallationPath: not null } assets)
        {
            _ = CampusRoomGeometry.AdditiveShader;
            _assetWorker = new CampusAssetWorker(assets);
        }

        if (_preparingDeparture)
        {
            SetProcessInput(false);
            SetProcessUnhandledKeyInput(false);

            return;
        }

        InitializeCampus();
    }

    private void InitializeCampus()
    {
        GameSession session = GameSession.Instance;
        session.AttachCampus(_simulation, CanSaveSnapshot, CaptureVisibleState);
        session.ModuleCharacterChanged += ApplyModuleCharacter;
        TreeExiting += DisconnectModuleCharacters;
        _simulation.RefreshSettings();
        GameSettings.Instance.ValueChanged += ApplyAutoPlayerSettings;
        GameSettings.Instance.ValueChanged += ApplyEncounterBackgroundSettings;
        GameSettings.Instance.ValueChanged += ApplyVoiceSettings;
        TreeExiting += DisconnectVoiceSettings;
        _waitForRoom = WaitForRoom;
        _room.DoorSelected += WalkTo;
        _room.SpecialDoorSelected += WalkToSpecialDoor;
        _room.HasFollower = () => CanNavigate && _autonomy?.PlayerFollower is not null;
        _room.FloorSelected += WalkToFloor;
        _room.StatueSelected += WalkToStatue;
        _room.ClothesSelected += WalkToClothes;
        _room.CanChangeClothes = CanChangeClothes;
        _room.ClubChangeSelected += WalkToClubDesk;
        _room.CanChangeClub = CanChangeClub;
        _room.ClassmatePressed = TrySelectClassmate;

        if (OS.HasFeature("mobile"))
            _room.TouchInput = HandleRoomTouch;

        _population = new CampusPopulation
        {
            Name = "Classmates",
            Room = _room,
            Visible = false,
            HasAssetWorker = _assetWorker is not null,
            DeferVisibleAvatarAssembly = _preparingDeparture
        };

        AddChild(_population);
        AddCampusSubtitles();

        _hud = new CampusHud
        {
            Name = "HUD"
        };

        _hud.Configure(_details.Weekday, _details.Roster.Count);
        _hud.MapRequested += OpenMap;
        _hud.AdvanceRequested += () => Advance(true);
        _hud.RosterRequested += RequestHudRoster;
        _hud.CommandsRequested += () => CueRequested?.Invoke(CampusCue.Open);
        _hud.CommandSelected += StartPlayerGroup;
        AddChild(_hud);
        _hud.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _map = new CampusMap
        {
            Name = "MapOverlay"
        };

        AddChild(_map);
        _map.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _map.RoomSelected += WalkTo;
        uint roomLayer = _room.VisibilityLayer;
        uint hudLayer = _hud.VisibilityLayer;
        _map.VisibilityChanged += UpdateMapCover;

        void UpdateMapCover()
        {
            // The opaque map covers both canvases. Keep visibility and focus intact for input and checkpoints.
            bool covered = _map.IsVisibleInTree();
            _room.VisibilityLayer = covered ? 0 : roomLayer;
            _hud.VisibilityLayer = covered ? 0 : hudLayer;
            _room.QueueRoomDraw();
        }

        _map.Closed += hideFocus =>
        {
            CueRequested?.Invoke(CampusCue.Back);
            PauseRoomActors(false);
            _controls.MapClosed(hideFocus);
            RefreshHud();
        };

        _actor = new Node3D
        {
            Name = "Player"
        };

        RoomAvailable = ShowRoom(_resumeSnapshot?.World.PlayerLocation.Room ?? (int)CampusRoom.Station);

        if (RoomAvailable)
        {
            _simulation.CreateWorld(_room.CampusRooms);
            _world.ActorMoved += StopDepartedVoice;
            _population.Configure(_details, _world, ReadAnimationPresentation);
            _world.SchoolDay.ModuleAppearanceChanged += RefreshModulePlayerAppearance;
            TreeExiting += DisconnectModulePlayerAppearance;
            _simulation.InitializeWorld(new CampusActorLocation(_currentRoom, _actor.Transform), _initialPregnancyExpulsion);
            _actor.Transform = _world.PlayerLocation.Pose;

            ShowClassmates();

            _simulation.StartAutonomy(new CampusAutonomyCallbacks(ReadPlayerLocation, PlayerArrived, _population.GestureDuration)
            {
                ReadMember = Assets.Instance.ReadMember,
                Ambience = _musicTiming,
                PrepareSpeech = PrepareOverheardVoice,
                PlayPublicVoice = PlayPublicVoiceCue,
                PrepareGroupLine = PreparePlayerGroupLine,
                ReadManualPlayerBodySlot = () => _avatar?.BodyAnimationSlot
            });

            _autonomy!.SpeechStopped += StopNpcLine;
            _autonomy.SpecialNoticeRemovalRequested += QueueSpecialRemoval;
            _autonomy.PlayerSpecialAttackRequested = OpenPlayerSpecialAttack;
            _autonomy.NpcSpecialAttackCompleted += QueueNpcSpecialAttack;
            _autonomy.PlayerPregnancyRevealRequested = OpenPlayerPregnancyReveal;
            _autonomy.EncounterTerminalAllowed = CanCommitEncounterTerminal;
            _autonomy.PlayerEffortRequested += StartEffortPrompt;
            _autonomy.PlayerActivityFinished += FinishPlayerActivity;
            _autonomy.PlayerActivityResultRequested += PresentPlayerActivityResult;
            _autonomy.AutomaticDateReturnRequested += PresentAutomaticDateReturn;
            _autonomy.PlayerEncounterGroupFall = ShowFallenPlayer;
            _autonomy.StartPlayerGroupEncounterApproach = StartPlayerGroupEncounterApproach;
            _autonomy.PlayerGroupEncounterApproachCancelled = CancelPlayerGroupEncounterApproach;
            _autonomy.PlayerGroupCall = PlayPlayerGroupCall;
            _autonomy.EncountersReady += RequestEncounters;
            _autonomy.PlayerPrompt = OpenIncomingConversation;
            _autonomy.PlayerConversationApproaching = PrepareIncomingConversationPartner;
            _autonomy.ClubMembershipChanged += RefreshClubMember;
            _autonomy.PublicSlapPrompt = OpenPublicSlap;
            _autonomy.ManualInterventionPrompt = OpenManualIntervention;
            _autonomy.ManualInterventionCancelled += CancelManualIntervention;
            _autonomy.CanAskPlayerToJoinGroup = CanOpenIncomingGroup;
            _autonomy.OpenIncomingGroup = OpenIncomingGroup;
            _autonomy.MovePlayerForGroup = MovePlayerForGroup;
            _autonomy.ContinuePlayerGroupStationExit = ContinuePlayerGroupStationExit;

            try
            {
                CharacterAppearanceState appearance = _resumeSnapshot is null ? CharacterAppearanceState.Uniform : _world.SchoolDay.Appearance(_details.PlayerSeat);
                _avatar = TakePreparedPlayer(appearance) is { } prepared ? CampusAvatar.Build(prepared, true) : CampusAvatar.Build(_player, appearance, true);
                _avatar.UsesRosterClock = true;
                _actor.AddChild(_avatar);
                _avatar.SetRoomFootwear(_currentRoom);
                CampusAvatar playerAvatar = _avatar;
                bool carryingBag = _world.SchoolDay.CarryingBag(_details.PlayerSeat);
                playerAvatar.SetCarryingBag(carryingBag);
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
            {
                var playerModelWarning = $"Could not load the campus player model. {error.Message}";
                Assets.Log?.Warn(playerModelWarning);
                ShowNotice("The selected player's campus model could not be loaded.");
            }

            _simulation.RestorePlayerCheckpoint();
        }
        else
        {
            _actor.Free();
        }

        if (RoomAvailable && _resumeSnapshot is { } restored)
        {
            _population.SetAutoPlayerAvatar(_avatar);
            SetMeta("auto_player", _simulation.AutoPlayerControl);
            RefreshHud();
            RestoreVisibleState(restored.VisibleState);
            RestoredSnapshot = true;
            _simulation.Resume = null;
        }
        else
        {
            SyncAutoPlayerControl();
            RefreshHud();
        }
    }

    private void ApplyAutoPlayerSettings(string group, string key)
    {
        if (group == "additional" && key is "period_minutes" or "period_length_enabled" or "npc_speed_enabled" or "npc_speed")
            _simulation.RefreshSettings();

        if ((group, key) is ("additional", GameSettings.BuiltInBackgroundsKey) && RoomAvailable)
        {
            _preparingRoom = null;
            _roomRequests.Clear();
            _nextWarmRoom = FirstAnticipatedRoom;
            _room.Art.ClearRoomArt();
            _room.ShowRoom(_room.PresentedRoom, _room.PresentedEvening);
        }

        if ((group, key) is ("additional", GameSettings.CampusModelsKey))
        {
            if (_lastConversationPartner is { } last)
            {
                if (ReferenceEquals(_conversationPartnerPreparation?.Preparation.ReadyModels, last))
                    CancelConversationPartner();

                // A conversation already opening owns its prepared partner until display.
                if (_conversation is null)
                    ReleaseConversationPartner();
            }

            _population.ParkPlayer(null);
            _room.ApplyCampusModels();
        }

        if ((group, key) is ("additional", GameSettings.CampusPhysicsKey))
            _population.SetCampusPhysics(_avatar, GameSettings.Instance.CampusPhysics);

        if (GameSettings.IsShadowSetting(group, key))
            _room.ApplyCampusShadows();

        if ((group, key) is ("additional", GameSettings.AntialiasingKey))
            _room.QueueRoomDraw();

        if ((group, key) is ("additional", GameSettings.AutoPlayerKey) && RoomAvailable)
            RefreshHud();
    }

    internal CampusRosterStatus ReadRosterStatus(int seat)
    {
        if (_world.Location(seat) is not { } location)
            return new CampusRosterStatus(false, false);

        bool isAtHome = location.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome;
        bool track = _simulation.CanTrack(seat, location.Room);

        return new CampusRosterStatus(isAtHome, track);
    }

    internal void SelectRosterTarget(int seat)
    {
        if (!CanNavigate || !ReadRosterStatus(seat).CanTrack)
            return;

        if (InDoorway)
        {
            Travel.QueuePursuit(seat);
            ShowTarget(seat);
        }
        else
        {
            StartPursuit(seat);
        }
    }

    internal void RestoreRosterFocus(bool hideFocus)
    {
        _hud.RestoreRosterFocus(hideFocus);
    }

    internal bool DismissOverlay(bool hideFocus)
    {
        if (_map.Visible)
            _map.Back(hideFocus);
        else if (_clubPicker is not null)
            _clubPicker.Back();
        else if (_clothesSelector is not null)
            _clothesSelector.Back();
        else if (_groupSubject is not null)
            CloseGroupSubject();
        else if (_touchChoices is not null)
            ClearRoomTouch();
        else
            return _hud.CloseCommands(hideFocus);

        return true;
    }

    private void RequestHudRoster()
    {
        StopNpcVoice();

        // DEVIATION: original campus roster button opened the regular roster; now holding right mouse opens the statue roster. Reason: enable AAU's portable Jizou shortcut.
        if (Input.IsMouseButtonPressed(MouseButton.Right))
            StatueRequested?.Invoke();
        else
            RosterRequested?.Invoke();
    }

    public override void _Input(InputEvent input)
    {
        // Android can resend the original press after the exit labels have appeared beneath it.
        if ((_floorPress.HasValue || _hideDoorsAt != 0) && input is InputEventScreenTouch { Pressed: true, LongPress: true } hold && hold.Index == _finger)
        {
            GetViewport().SetInputAsHandled();

            return;
        }

        if (HandleEncounterTerminalInput(input))
            return;

        if (HandleScheduledInput(input))
            return;

        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } or InputEventScreenTouch { Pressed: true } && _conversation is null && Time.GetTicksMsec() < _campusPressAllowedAt && IsVisibleInTree())
        {
            GetViewport().SetInputAsHandled();

            return;
        }

        if (_clubPicker is not null && (input.IsActionPressed("menu_back") || (input.IsActionPressed("ui_cancel") && !MenuShortcuts.IsQuitShortcut(input))))
        {
            GetViewport().SetInputAsHandled();
            _clubPicker.Back();

            return;
        }

        if (HandleRoomSelectionInput(input))
        {
            GetViewport().SetInputAsHandled();

            return;
        }

        if (!input.IsActionPressed("menu_back"))
            return;

        if (_groupSubject is not null)
        {
            GetViewport().SetInputAsHandled();
            CloseGroupSubject();

            return;
        }

        if (_autonomy?.DoorTrip is not null)
        {
            StopWalking();
            RefreshHud();
        }
        else if (ReadControlAvailability().CanUseRoomControls && _world?.PlayerTravel is { } travel && (travel.Walking || travel.PursuitSeat.HasValue))
        {
            StopWalking();
        }
        else
        {
            return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key || ShortcutBindings.Code(key) != Key.M || !ReadControlAvailability().CanUseRoomControls)
            return;

        ShowMap();
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (_preparingDeparture)
        {
            WarmDeparture();

            return;
        }

        if (_floorPress.HasValue || _touchChoices is not null)
            UpdateRoomTouch();

        WarmCampusAssets();

        if (ProcessEncounterTerminal(delta))
            return;

        if (RoomProjectionPending && !CampusSchedule.IsFreeTime(Period))
            ProjectPlayerLocation();

        if (_clubPicker is not null)
        {
            if (AutoPlayer)
                CloseClubPicker();

            return;
        }

        if (_clothesSelector is not null)
        {
            if (AutoPlayer)
                CloseClothesSelector();

            return;
        }

        if (ProcessScheduledPeriod(delta))
        {
            if (_periodTransition is not null)
                UpdateClassmateRing();

            return;
        }

        if (HasActiveEncounter)
        {
            TickEncounterWorld(delta);

            return;
        }

        if (!RoomAvailable || _map.Visible || _goingHome || _groupSubject is not null)
            return;

        bool periodExpired = _simulation.TickPeriodClock(delta);

        // The native campus controller keeps its clock running while ordinary dialogue is open.
        if (_conversation is not null)
            return;

        if (ProcessActivityPresentation(delta) || ProcessSkipClassActivity(delta) || ProcessIncomingGroup(delta) || ProcessEffortPrompt(delta) || ProcessFight(delta) || ProcessOuting(delta) || ProcessActivityResult(delta))
            return;

        if (!CanProcess() || _conversation is not null || _activities.IncomingGroup is not null)
            return;

        if (CanAdvanceManualTravel)
        {
            if (Travel.CanRefreshPursuit)
                PresentRoute(_simulation.RefreshPursuit(delta));

            AdvanceManualTravel(delta);
        }

        if (_conversation is not null)
            return;

        UpdateClassmateRing();

        if (periodExpired || Travel.AdvanceRequested)
            Advance(false);
    }

    private CampusControlAvailability ReadControlAvailability(bool ignorePeriodTransition = false)
    {
        bool ready = RoomAvailable && CampusSchedule.IsFreeTime(Period) && !_goingHome;
        bool forcedTravel = ForcedTravel;
        bool manual = !AutoPlayer && !RoomProjectionPending && !forcedTravel;
        CampusControlLock locks = CampusControlLock.None;

        if (_autonomy?.IsPlayerRecoveringFromFall == true || _terminalRequestPending || _encounterTerminalActive || (!ignorePeriodTransition && _periodTransition is not null) || HasActiveEncounter || _conversation is not null || _groupSubject is not null || _groupArrivalPresentation || (_simulation.PlayerBusy && !forcedTravel))
            locks |= CampusControlLock.Event;

        if (_map?.Visible == true)
            locks |= CampusControlLock.Modal;

        if (InDoorway)
            locks |= CampusControlLock.PlayerAction;

        return new CampusControlAvailability(ready, manual, locks);
    }

    private void UpdateClassmateRing()
    {
        if (!CanSelectRoomClassmate)
        {
            _population.MarkClassmate(null);

            return;
        }

        int? selectedSeat = SelectedRoomClassmate();

        if (selectedSeat is not { } seat || _autonomy?.IsLunchWithdrawn(seat) == true || _world.Location(seat) is not { } location || location.Room != _currentRoom || !_population.IsVisibleClassmate(seat))
        {
            _population.MarkClassmate(null);

            return;
        }

        if (PeriodContactLocked)
        {
            _population.MarkClassmate(seat, CampusRing.Unavailable);

            return;
        }

        CampusRing ring = _autonomy?.ReadPlayerContactStatus(seat) switch
        {
            CampusPlayerContactStatus.Unavailable => CampusRing.Unavailable,
            CampusPlayerContactStatus.Available => CampusRing.Available,
            CampusPlayerContactStatus.Interruptible => CampusRing.Busy,
            null => CampusRing.None,
            _ => throw new InvalidOperationException("Unknown player contact status.")
        };

        _population.MarkClassmate(seat, ring);
    }

    private void OpenMap()
    {
        if (ReadControlAvailability().CanUseRoomControls)
            ShowMap();
    }

    private void ShowMap()
    {
        _map.Open(_currentRoom, _world, new MeetingRoster(_details, GameSession.Instance.Social));

        if (_map.Visible)
        {
            StopNpcVoice();
            PauseRoomActors(true);
            CueRequested?.Invoke(CampusCue.Open);
        }

        RefreshHud();
    }

    private bool TrySelectClassmate(Vector2 position)
    {
        if (ClassmateAt(position, []).Seat is not { } seat)
            return false;

        StartPursuit(seat);

        return true;
    }

    private CampusPopulation.ClassmatePick ClassmateAt(Vector2 position, Span<CampusPopulation.TouchPose> poses)
    {
        CampusPointerRay? ray = ReadControlAvailability().CanUseRoomControls ? _room.PointerRay(position, true) : null;

        if (ray is null && poses.IsEmpty)
            return default;

        float nearest = ray is { } pointer && _avatar is { } player ? pointer.PickDistance(player.GlobalPosition, player.HeadPosition) : float.PositiveInfinity;

        return _population.PickVisibleClassmate(ray, nearest, poses);
    }

    private void ChangeClub(int seat, int club)
    {
        if (GameSession.Instance.ChangeCampusClub(_details, seat, club) is { } member)
            RefreshClubMember(seat, member);
    }

    private void ApplyModuleCharacter(int seat, RosterMember member)
    {
        if (_simulation.ApplyModuleCharacter(seat, member))
            RefreshClubMember(seat, member);
    }

    private void DisconnectModuleCharacters()
    {
        GameSession.Instance.ModuleCharacterChanged -= ApplyModuleCharacter;
    }

    private void RefreshClubMember(int seat, RosterMember member)
    {
        if (seat == _details.PlayerSeat)
            _player = member;
    }

    private void RequestEncounters(IReadOnlyList<CampusEncounterRequest> encounters)
    {
        RequestEncounters(encounters, null);
    }

    private void RequestEncounters(IReadOnlyList<CampusEncounterRequest> encounters, CharacterModel.PreparedEncounterModels? partner)
    {
        if (EncountersRequested is { } open)
            open(encounters, partner);
        else if (encounters.Any(pair => pair.InitiatorSeat == _details.PlayerSeat || pair.RecipientSeat == _details.PlayerSeat))
            ShowNotice("This encounter scene is unavailable.");
    }

    internal void ShowNotice(string message)
    {
        NoticeRequested?.Invoke(message);
    }

    internal void StoreEncounterPlayer(CharacterModel.PreparedEncounterModels? player)
    {
        ReleaseEncounterPlayer();

        if (player is null)
            return;

        _parkedPlayer = player.Rendered!.Park();
        player.Suspend!();
        EncounterPlayer = player;
        TreeExiting += ReleaseEncounterPlayer;
    }

    internal void ReleaseEncounterPlayer()
    {
        if (EncounterPlayer is null)
            return;

        TreeExiting -= ReleaseEncounterPlayer;
        _parkedPlayer?.QueueFree();
        _parkedPlayer = null;
        EncounterPlayer = null;
    }

    internal Task<PreparedRoomArt?>? PrepareEncounterBackdrop(CampusEncounterRequest request, CancellationToken cancellation) => _room.Art.PrepareEncounterBackdrop(request.EncounterRoom, Period == CampusPeriod.Evening, cancellation);

    internal Control EncounterBackdrop(CampusEncounterRequest request, PreparedRoomArt? prepared = null)
    {
        CampusRoomView roomView = _room;
        int encounterRoom = request.EncounterRoom;
        bool isEvening = Period == CampusPeriod.Evening;

        if (prepared is not null && prepared.Key == new RoomArtKey(encounterRoom, isEvening))
        {
            roomView.Art.CacheBackdropImages(prepared);

            if (!roomView.Art.CampusRooms.Rooms.ContainsKey(encounterRoom))
                roomView.Art.LoadPrivateBackdrops(prepared.Key, prepared.Layers);
        }

        return roomView.CreateEncounterBackdrop(encounterRoom, isEvening);
    }

    private bool ShowRoom(int roomId, bool? evening = null, string? crossing = null, bool deferRoomChange = false)
    {
        bool showEvening = evening ?? Period == CampusPeriod.Evening;

        if (!_room.ShowRoom(roomId, showEvening, crossing))
            return false;

        FinishRoomEntry(roomId, crossing, deferRoomChange: deferRoomChange);

        return true;
    }

    private void FinishRoomEntry(int roomId, string? crossing, bool projectingPlayerLocation = false, bool deferRoomChange = false)
    {
        if (projectingPlayerLocation || roomId != _currentRoom)
            StopNpcVoice();

        Transform3D transform = projectingPlayerLocation || (crossing is null && roomId == _currentRoom && _actor.GetParent() is not null) ? PlayerTransform : _room.SpawnTransform;

        if (projectingPlayerLocation)
            _actor.Transform = transform;
        else
            PlayerTransform = transform;

        if (_actor.GetParent() is null)
            _room.ActorRoot!.AddChild(_actor);

        if (!_playerVisibilityBeforeEncounter.HasValue)
            _actor.Show();

        _currentRoom = roomId;
        _avatar?.SetRoomFootwear(roomId);

        if (_world is { } world)
        {
            if (!projectingPlayerLocation)
                world.EnterPlayerRoom(roomId, transform, deferRoomChange);

            RefreshPlayerAppearance();

            if (_avatar is { } avatar)
            {
                bool carryingBag = world.SchoolDay.CarryingBag(_details.PlayerSeat);
                avatar.SetCarryingBag(carryingBag);
            }
        }

        SetMeta("room_id", roomId);
        _room.RefreshClothesControl();

        if (_world?.PlayerTravel.DismissalDestination == roomId)
            // GetOut completes on room entry, before the arrival path finishes (5A8670).
            FinishDismissal();

        if (ForcedTravel)
            _room.SetHotspotsVisible(false);
    }

    private void ShowClassmates()
    {
        _population.ShowRoom(_currentRoom, _room.ActorRoot!);
    }

    private void PauseRoomActors(bool paused)
    {
        if (paused)
            _population.MarkClassmate(null);

        _room.ActorRoot!.ProcessMode = paused ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
    }

    private void RefreshHud()
    {
        SetMeta("period", (int)Period);
        bool forcedTravel = ForcedTravel;
        _controls.Refresh(_hud, ReadControlAvailability(), Period, forcedTravel);
        _room.SetHotspotsVisible(!forcedTravel);
        _room.RefreshClothesControl();
    }
}