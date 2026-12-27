using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Events;
using AAReborn.Rendering;
using AAReborn.Settings;
using AAReborn.Storage.Saves;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Ui.Campus;

internal enum CampusCue
{
    Open = 0,
    Confirm = 1,
    Back = 2
}

public partial class CampusScreen : Control
{
    private const ulong PostConversationDelayMilliseconds = 250;
    private const int MinimumBefriendGroupSize = 3;
    private const float VolumePercentScale = 100f;
    private const float OverheardVoiceGain = 0.95f;
    private readonly CampusUi _controls = new();

    // Hold Godot's script registrations across collections between conversations.
    private readonly CSharpScript _conversationScript = GD.Load<CSharpScript>("res://game/scripts/Ui/Campus/Dialogue/CampusConversation.cs");
    private readonly Dictionary<int, NpcVoice> _npcVoices = [];
    private readonly Dictionary<int, WeakReference<CampusVoicePlayback>> _pendingNpcVoices = [];
    private readonly CSharpScript _previewScript = GD.Load<CSharpScript>("res://game/scripts/Characters/Rendering/HighDetail/CharacterPreview.cs");
    private CampusPlayerActivities _activities = null!;

    private Node3D _actor = null!;
    private CampusAutonomy? _autonomy;
    private CampusAvatar? _avatar;
    private ulong _campusPressAllowedAt;
    private CampusConversation? _conversation;
    private int _currentRoom = (int)CampusRoom.Station;

    private ClassData _details = null!;
    private bool _goingHome;
    private RosterScreen? _groupSubject;
    private CampusHud _hud = null!;
    private CampusMap _map = null!;
    private Node? _parkedPlayer;
    private CampusPeriodClock _periodClock = null!;
    private RosterMember _player = null!;
    private bool _playerActivity;
    private CampusPopulation _population = null!;
    private CampusSnapshot? _resumeSnapshot;
    private CampusRoomView _room = null!;
    private Transform3D? _statueArrival;
    private CampusWorld _world = null!;
    private CampusPlayerTravel Travel => _world.PlayerTravel;
    internal CampusPeriod Period => _periodClock.Period;
    internal bool RestoredSnapshot { get; private set; }

    internal bool RoomAvailable { get; private set; }

    private bool CanAdvanceManualTravel => !AutoPlayer && !RoomProjectionPending && _autonomy?.ManualPlayerFollowingActivity != true;

    private bool CanNavigate => ReadControlAvailability().CanNavigate;

    private bool ForcedTravel => _world?.PlayerTravel.DismissalDestination is not null || _world?.PlayerTravel.ActivityDestination is not null || _activities.Departure is not null || _walkingGroupOutingExit || _autonomy?.ManualPlayerFollowingActivity == true;

    private bool InDoorway => _world?.PlayerTravel.InDoorway == true;

    private int VoiceListenerRoom => _worldEncounter?.EncounterRoom ?? _conversation?.InitialReply?.Encounter?.EncounterRoom ?? _currentRoom;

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
        _resumeSnapshot = resume?.Snapshot;

        if (_resumeSnapshot is { } saved && !details.Roster.Keys.SequenceEqual(saved.World.RosterOrder))
        {
            // Class saves keep file order, while the NPC scheduler shuffles the live campus roster.
            var orderedRoster = new Dictionary<int, RosterMember>(details.Roster.Count);

            foreach (int seat in saved.World.RosterOrder)
                orderedRoster.Add(seat, details.Roster[seat]);

            details = details with
            {
                Roster = orderedRoster
            };
        }

        _details = details;
        _player = player;
        _initialPregnancyExpulsion = pregnancyExpulsion;
        _activities = new CampusPlayerActivities(GameSession.Instance.Social);
        _periodClock = new CampusPeriodClock(GameSession.Instance.Social, details, Assets.Instance.ReadMember);

        if (_resumeSnapshot is { } snapshot)
            _periodClock.RestoreCheckpoint(snapshot.Clock, resume!.Period!.Value);
        else
            _periodClock.Reset(CampusPeriod.BeforeClass);
    }

    public override void _Ready()
    {
        _room = new CampusRoomView
        {
            Name = "Room",
            MouseFilter = MouseFilterEnum.Pass
        };

        AddChild(_room);
        _room.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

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
        session.AttachCampusClock(_periodClock, CanSaveSnapshot, CaptureSnapshot);
        session.ModuleCharacterChanged += ApplyModuleCharacter;
        TreeExiting += DisconnectModuleCharacters;
        RefreshSimulationSettings();
        GameSettings.Instance.ValueChanged += ApplyAutoPlayerSettings;
        GameSettings.Instance.ValueChanged += ApplyEncounterBackgroundSettings;
        GameSettings.Instance.ValueChanged += ApplyVoiceSettings;
        TreeExiting += DisconnectVoiceSettings;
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
            _world = new CampusWorld(_details, _room.Routes, _room.CampusRooms.ClassmateSpawns, new CampusMovementSources(() => Assets.Instance.Personalities, GameSettings.CampusPlayerSpeedMultiplier));
            _world.ActorMoved += StopDepartedVoice;
            _population.Configure(_details, _world, ReadAnimationPresentation);
            _world.SchoolDay.ModuleAppearanceChanged += RefreshModulePlayerAppearance;
            TreeExiting += DisconnectModulePlayerAppearance;
            bool beginMorning = _initialPregnancyExpulsion is null && Period == CampusPeriod.BeforeClass;
            session.InitializeCampusWorld(_world, new CampusActorLocation(_currentRoom, _actor.Transform), beginMorning, _resumeSnapshot?.World);
            _actor.Transform = _world.PlayerLocation.Pose;

            ShowClassmates();

            _autonomy = new CampusAutonomy(_details, _world, session.Social, new CampusAutonomyCallbacks(ReadPlayerLocation, PlayerArrived, _population.GestureDuration)
            {
                ReadMember = Assets.Instance.ReadMember,
                ChangeClub = session.ChangeCampusClub,
                Ambience = _musicTiming,
                PrepareSpeech = PrepareOverheardVoice,
                PlayPublicVoice = PlayPublicVoiceCue,
                PrepareGroupLine = PreparePlayerGroupLine,
                ReadManualPlayerBodySlot = () => _avatar?.BodyAnimationSlot,
                Checkpoint = _resumeSnapshot?.Autonomy
            });

            _autonomy.SpeechStopped += StopNpcLine;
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
            _autonomy.PlayerEncounterGroupCost = SpendPlayerEncounterGroupCost;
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

            if (_resumeSnapshot is { Player: { } savedPlayer })
                RestorePlayerCheckpoint(savedPlayer);
        }
        else
        {
            _actor.Free();
        }

        if (RoomAvailable && _resumeSnapshot is { } restored)
        {
            _population.SetAutoPlayerAvatar(_avatar);
            SetMeta("auto_player", _autoPlayerControl);
            RefreshHud();
            RestoreVisibleState(restored.VisibleState);
            RestoredSnapshot = true;
            _resumeSnapshot = null;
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
            RefreshSimulationSettings();

        if ((group, key) is ("additional", GameSettings.BuiltInBackgroundsKey) && RoomAvailable)
        {
            _preparingRoom = null;
            _roomRequests.Clear();
            _room.ClearRoomArt();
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
        bool isPrivateRoom = CampusRoomId.IsPrivateRoom(location.Room);
        bool track = seat != _details.PlayerSeat && !isPrivateRoom;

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
        if (input is not InputEventKey { Pressed: true, Echo: false } key || GameCameraShortcuts.Code(key) != Key.M || !ReadControlAvailability().CanUseRoomControls)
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

        bool periodExpired = TickPeriodClock(delta);

        // The native campus controller keeps its clock running while ordinary dialogue is open.
        if (_conversation is not null)
            return;

        if (ProcessActivityPresentation(delta) || ProcessSkipClassActivity(delta) || ProcessIncomingGroup(delta) || ProcessEffortPrompt(delta) || ProcessFight(delta) || ProcessOuting(delta) || ProcessActivityResult(delta))
            return;

        if (!CanProcess() || _conversation is not null || _activities.IncomingGroup is not null)
            return;

        if (CanAdvanceManualTravel)
        {
            RefreshPursuit(delta);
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

        if (_autonomy?.IsPlayerSlapRecovering == true || _terminalRequestPending || _encounterTerminalActive || (!ignorePeriodTransition && _periodTransition is not null) || HasActiveEncounter || _conversation is not null || _groupSubject is not null || _groupArrivalPresentation || (_playerActivity && !forcedTravel))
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

    private void WalkTo(int destination)
    {
        if (!CanNavigate || InDoorway)
            return;

        if (Travel.PlanRoute(_currentRoom, destination) is not { } route)
            return;

        _autonomy?.TakeManualPlayerControl();

        if (!QueueRoomRoute(route))
            return;

        if (_map.Visible)
        {
            _map.Close();
            PauseRoomActors(false);
            CueRequested?.Invoke(CampusCue.Confirm);
            RefreshHud();
        }

        _autonomy?.CheckFollowerDestination(destination);
    }

    private bool QueueRoomRoute(int destination) => Travel.PlanRoute(_currentRoom, destination) is { } path && QueueRoomRoute(path);

    private bool QueueRoomRoute(IReadOnlyList<int> path)
    {
        StopWalking();
        Travel.QueueRoute(path);

        return StartNextLeg();
    }

    private CampusActorLocation? ReadPursuitTarget(int seat)
    {
        if (_world.Location(seat) is not { } location || (_playerGroupEncounterApproach?.RecipientSeat != seat && CampusRoomId.IsPrivateRoom(location.Room)))
            return null;

        return location;
    }

    private void StopPursuit(int seat)
    {
        if (Travel.PursuitSeat == seat || Travel.QueuedPursuitSeat == seat)
            StopWalking();
    }

    private void StartPursuit(int seat)
    {
        if (ReadPursuitTarget(seat) is not { } targetLocation)
        {
            StopPursuit(seat);

            return;
        }

        if (_autonomy?.IsLunchWithdrawn(seat) == true)
        {
            _autonomy.TakeManualPlayerControl();
            StopWalking();
            SelectRoomClassmate(seat);
            UpdateClassmateRing();

            return;
        }

        bool sameRoom = targetLocation.Room == _currentRoom;
        IReadOnlyList<int>? path = sameRoom ? null : Travel.PlanRoute(_currentRoom, targetLocation.Room);

        if (!sameRoom && path is null)
        {
            StopPursuit(seat);
            ShowNotice("There is no walkable route to that classmate.");

            return;
        }

        _autonomy?.TakeManualPlayerControl();

        if (path is null)
            StopWalking();
        else if (!QueueRoomRoute(path))
            return;

        Travel.BeginPursuit(seat);
        SelectRoomClassmate(seat);

        if (sameRoom)
            ApproachClassmate(targetLocation.Pose.Origin);
    }

    private void ShowTarget(int seat)
    {
        RosterMember member = _details.Roster[seat];
        CampusHud campusHud = _hud;
        var targetName = $"{member.Family} {member.Given}";
        campusHud.SetTarget(targetName);
    }

    private void ApproachClassmate(Vector3 targetPosition)
    {
        IReadOnlyList<Vector3> path = _room.PathToClassmate(PlayerPosition, targetPosition);

        if (path.Count == 0)
        {
            if (Travel.PursuitSeat is { } seat && _autonomy?.IsChangingRooms(seat) == true)
            {
                Travel.ClearWaypoints();
                Travel.BeginApproach(targetPosition);
                StopPlayerRunning();

                return;
            }

            StopWalking();
            ShowNotice("There is no walkable route to that classmate.");

            return;
        }

        Travel.BeginApproach(targetPosition);

        if (CampusPlayerTravel.WithinApproachDistance(PlayerPosition, targetPosition))
        {
            FinishApproach(targetPosition);
        }
        else
        {
            if (_playerGroupEncounterApproach is null && Travel.PursuitSeat is { } partner)
                PrepareConversationPartner(partner);

            SetWaypoints(path);
        }
    }

    private void RefreshPursuit(double delta)
    {
        // Finish the last doorway segment before automatically rerouting. Manual input can replace it.
        if (!Travel.CanRefreshPursuit || Travel.PursuitSeat is not { } seat)
            return;

        if (ReadPursuitTarget(seat) is not { } targetLocation)
        {
            StopWalking();

            return;
        }

        switch (Travel.RefreshPursuit(delta, ReadPlayerLocation(), targetLocation))
        {
            case CampusPursuitUpdate.Arrive:
                FinishApproach(targetLocation.Pose.Origin);

                break;
            case CampusPursuitUpdate.Replan:
                StartPursuit(seat);

                break;
            case CampusPursuitUpdate.Approach:
                ApproachClassmate(targetLocation.Pose.Origin);

                break;
            case CampusPursuitUpdate.None:
                break;
            default:
                throw new InvalidOperationException("Unknown campus pursuit update.");
        }
    }

    private void FinishApproach(Vector3 targetPosition)
    {
        if (Travel.ContinueApproach(PlayerPosition, targetPosition))
        {
            ApproachClassmate(targetPosition);

            return;
        }

        Vector3 facing = targetPosition - PlayerPosition;

        // DEVIATION: original AAReborn changed only the approach model's yaw. Gameplay now commits the facing. Reason: subsequent actions read the gameplay pose.
        if (facing.X != 0 || facing.Z != 0)
            FacePlayer(Mathf.Atan2(facing.X, facing.Z));

        int? targetSeat = Travel.FinishPursuit();
        StopPlayerRunning();

        if (targetSeat is { } partner)
        {
            if (CompletePlayerGroupEncounterApproach(partner))
                return;

            OpenConversation(partner);
        }
    }

    private bool TryFinishPursuitOnStep(Vector3 stepEnd)
    {
        if (!Travel.Approaching || Travel.PursuitSeat is not { } seat || _world.Location(seat) is not { } target || target.Room != _currentRoom)
            return false;

        if (CampusPlayerTravel.ApproachContact(PlayerPosition, stepEnd, target.Pose.Origin) is not { } contact)
            return false;

        PlayerPosition = contact;
        FinishApproach(target.Pose.Origin);

        return true;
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

        float nearest = ray is { } pointer && _avatar is { } player ? CampusAvatar.PickDistance(pointer.Origin, pointer.Direction, player.GlobalPosition, player.HeadPosition) : float.PositiveInfinity;

        return _population.PickVisibleClassmate(ray, nearest, poses);
    }

    private bool OpenIncomingConversation(int seat, NpcPlan plan)
    {
        if (_map.Visible || InDoorway)
            return false;

        return OpenConversation(seat, plan);
    }

    private bool OpenConversation(int partnerSeat, NpcPlan? incoming = null, CampusConversation.FightReply? fightResult = null, CampusConversation.DoorReply? initialReply = null, bool publicSlap = false, CampusConversation.EncounterEnding? encounterEnding = null, CampusSocialOutcome? homeContinuation = null, int? dateReturnOutcome = null, int? dateInitiatorSeat = null)
    {
        if (!CanNavigate || _world.Location(partnerSeat) is not { } partner || (partner.Room != _currentRoom && initialReply is null && encounterEnding is null))
            return false;

        bool ordinaryContact = !publicSlap && incoming is null && fightResult is null && initialReply is null && encounterEnding is null && homeContinuation is null;
        CampusPlayerContact? contact = ordinaryContact ? _autonomy!.ResolvePlayerContact(partnerSeat, _currentRoom) : null;

        if (contact is { Status: CampusPlayerContactStatus.Unavailable } || (publicSlap && _autonomy?.CanStartPlayerActivity(partnerSeat) == false))
        {
            ShowNotice("That classmate is busy.");

            return false;
        }

        int? interruptedPartner = contact?.PartnerSeat;
        bool ordinaryGreeting = ordinaryContact && interruptedPartner is null;
        bool manualPromisedDate = ordinaryGreeting && _autonomy!.IsPromisedDateContact(_details.PlayerSeat, partnerSeat);
        bool isPromisedDate = manualPromisedDate || incoming is { Action: (int)CampusAction.PromisedDate };
        CampusGreetingContext? greetingContext = ordinaryGreeting && !manualPromisedDate ? _autonomy!.BeginManualGreetingContact(partnerSeat) : null;

        if (manualPromisedDate)
            _autonomy!.BeginManualPromisedDateContact(partnerSeat);

        PendingConversationPartner? preparation = ordinaryContact || incoming is not null ? TakeConversationPartner(partnerSeat) : null;
        _population.MarkClassmate(null);
        StopWalking();
        Vector3 towardPartner = partner.Pose.Origin - PlayerPosition;

        if (partner.Room == _currentRoom && (towardPartner.X != 0 || towardPartner.Z != 0))
        {
            float partnerYaw = Mathf.Atan2(towardPartner.X, towardPartner.Z);
            FacePlayer(partnerYaw);
        }

        if (interruptedPartner is null && !publicSlap)
        {
            Vector3 towardPlayer = PlayerPosition - partner.Pose.Origin;

            if (partner.Room == _currentRoom && (towardPlayer.X != 0 || towardPlayer.Z != 0))
            {
                float playerYaw = Mathf.Atan2(towardPlayer.X, towardPlayer.Z);
                var facing = new Basis(Vector3.Up, playerYaw);
                var partnerPose = new Transform3D(facing, partner.Pose.Origin);
                _world.Move(partnerSeat, _currentRoom, partnerPose);
            }
        }

        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        CampusSocialState social = GameSession.Instance.Social;
        CampusEncounterRequest? entryEncounter = initialReply?.Encounter;
        Control? entryBackdrop = entryEncounter is not null ? EncounterBackdrop(entryEncounter) : null;

        if (entryEncounter is not null)
            _autonomy!.StageEncounterPose(entryEncounter);

        int conversationRoom = entryEncounter?.EncounterRoom ?? _currentRoom;
        int roomOccupants = _autonomy!.RoomOccupants(conversationRoom);

        void RequestCue(CampusCue cue)
        {
            CueRequested?.Invoke(cue);
        }

        _conversation = new CampusConversation
        {
            Name = "Conversation",
            RoomId = conversationRoom,
            RoomWind = _population.WindForRoom(conversationRoom),
            Period = Period,
            RoomOccupants = roomOccupants,
            MeetingWorld = _world,
            FightResult = fightResult,
            InitialReply = initialReply,
            EntryBackdrop = entryBackdrop,
            HomeContinuation = homeContinuation,
            EncounterEndingResult = encounterEnding?.Result,
            PreviousEncounterAppearance = encounterEnding?.Appearance,
            IsPromisedDate = isPromisedDate,
            DateInitiatorSeat = isPromisedDate ? dateInitiatorSeat ?? (manualPromisedDate ? _details.PlayerSeat : partnerSeat) : null,
            DateReturnOutcomeTier = dateReturnOutcome,
            GreetingContext = greetingContext,
            PreparedPartner = encounterEnding?.Models,
            PartnerPreparation = preparation,
            InterruptionPreparation = interruptedPartner is { } otherSeat ? TakeConversationPartner(otherSeat) : null
        };

        _conversation.Configure(_details, social, partnerSeat);

        if (publicSlap)
        {
            _conversation.ConfigurePublicSlap();
        }
        else if (!isPromisedDate && incoming is { } proposal)
        {
            _conversation.ConfigureIncoming(proposal, partnerSeat);
        }
        else if (interruptedPartner is { } interruptedPartnerSeat)
        {
            CampusEncounterRequest? interruptedEncounter = _autonomy.BeginPlayerEncounterInterruption(partnerSeat, interruptedPartnerSeat);
            _conversation.ConfigureInterruption(interruptedPartnerSeat, interruptedEncounter);
        }

        StopConversationVoices(_conversation);
        _conversation.ThreeCharacterEncounterStarted += BeginThreeCharacterEncounter;
        _conversation.Closed += CloseConversation;
        _conversation.ActionResolved += ApplyConversationAction;
        _conversation.ReplyStarted += StartPairedGesture;
        _conversation.CueRequested += RequestCue;
        _conversation.GreetingStartledConsumed += () => _autonomy!.ConsumeGreetingStartled(partnerSeat);
        _conversation.GustReactionRequested += BeginGustReaction;
        _hud.Hide();
        PauseRoomActors(true);
        AddChild(_conversation);
        RefreshSimulationReservations();

        return true;
    }

    private void CloseConversation()
    {
        if (_conversation is not { } conversation)
            return;

        StopPairedGesture();

        if (VoiceListenerRoom != _currentRoom)
            StopNpcVoice();

        _conversation = null;
        _autonomy?.CloseConversationInterruption(conversation.InterruptedEncounter, conversation.EncounterResult, conversation.PartnerSeat, conversation.ResolvedInterruptionPartner);
        CampusManualFight? completedFight = conversation.FightResult is not null ? _manualFight : null;

        if (conversation.CompletedDate)
            _autonomy?.CompletePromisedDateReturn(conversation.PartnerSeat);
        else if (!conversation.DepartingDate && !CloseManualIntervention(conversation) && !ClosePublicSlap(conversation) && !CloseManualFight(conversation))
            _autonomy?.ReleaseConversationReservation(conversation.PartnerSeat, conversation.Outcome);

        if (conversation.GreetingContext is not null)
            _autonomy?.CompleteManualGreeting(conversation.PartnerSeat);

        conversation.DeferFightConversationEnd = conversation.Outcome is { Action: (int)CampusAction.Fight, Response: (int)CampusResponse.Accepted };
        CharacterModel.PreparedEncounterModels? partner = conversation.PartnerModels;
        RemoveChild(conversation);
        conversation.QueueFree();
        PauseRoomActors(false);

        if (conversation.GustReaction)
        {
            _autonomy?.BeginManualFallRecovery(CampusAction.GustOfWind);
            ShowFallenPlayer();
        }

        RefreshSimulationReservations();
        _hud.SetTarget("");
        _hud.Show();
        _campusPressAllowedAt = Time.GetTicksMsec() + PostConversationDelayMilliseconds;
        completedFight?.EndConversation();

        if (conversation.EncounterResult is { } encounterResult && conversation.InterruptedEncounter is { } interruptedEncounter)
        {
            GameSession.Instance.CompletePlayerEncounterInterruption(interruptedEncounter, encounterResult, _autonomy);
            EncounterInterruptionResolved?.Invoke(interruptedEncounter, encounterResult);
            RefreshHud();

            return;
        }

        if (conversation.DepartingDate)
        {
            BeginPromisedDateDeparture(conversation.PartnerSeat, conversation.DateInitiatorSeat!.Value);
            RefreshSimulationReservations();

            return;
        }

        if (conversation.CompletedDate)
        {
            RefreshSimulationReservations();
            RefreshHud();

            return;
        }

        if (conversation.EncounterEndingResult is not null && BeginHomeEncounterReturn())
        {
            RefreshSimulationReservations();
            RefreshHud();

            return;
        }

        CampusReplyResult reply = conversation.ResolveReplyContinuation(_currentRoom);

        if (!GameSettings.Instance.HighPolyCampus && reply.Continuation is not (CampusReplyContinuation.Encounter or CampusReplyContinuation.DoorEncounter))
            StoreConversationPartner(partner);

        switch (reply.Continuation)
        {
            case CampusReplyContinuation.DoorEncounter:
                BeginSpecialDoorEncounter(reply.Encounter!, partner);

                break;
            case CampusReplyContinuation.Encounter:
                RequestEncounters([reply.Encounter!], partner);

                break;
            case CampusReplyContinuation.Recruitment:
                ApplyRecruitment(reply.Outcome!, CampusRecruitmentMilestone.ReplyClosed);

                break;
            case CampusReplyContinuation.Fight:
                StartFight(reply.Outcome!);

                break;
            case CampusReplyContinuation.Follow:
                StartFollowingNpc(reply.Outcome!, conversation.DisplacedCommand);

                break;
            case CampusReplyContinuation.Activity:
                if (!HandleIncomingReaction(reply.Outcome!) && _autonomy?.ExecutePlayerOrder(reply.Outcome!) != true)
                    StartPlayerActivity(reply.Outcome!);

                break;
            case CampusReplyContinuation.None:
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }

        RefreshSimulationReservations();
        RefreshHud();
    }

    private void ApplyConversationAction(CampusSocialOutcome outcome)
    {
        _periodClock.ChargeConversation(outcome, TimedPeriod);
        // 458D70 updates the manual recipient's club before the reply effects.
        ApplyRecruitment(outcome, CampusRecruitmentMilestone.Accepted);
    }

    private void ApplyRecruitment(CampusSocialOutcome outcome, CampusRecruitmentMilestone milestone)
    {
        if (GameSession.Instance.ApplyCampusRecruitment(_details, outcome, milestone) is { } member && outcome.RecipientSeat == _details.PlayerSeat)
            _player = member;
    }

    private void ChangeClub(int seat, int club)
    {
        if (GameSession.Instance.ChangeCampusClub(_details, seat, club) is { } member)
            RefreshClubMember(seat, member);
    }

    private void ApplyModuleCharacter(int seat, RosterMember member)
    {
        if (_details.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
            return;

        _details.Roster[seat] = member;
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

    private void StartPlayerActivity(CampusSocialOutcome outcome)
    {
        if (_autonomy is not { } autonomy || autonomy.PlanManualPlayerActivity(outcome, _currentRoom, AutoPlayer) is not { } route || (!route.FollowsInitiator && route.Destination != _currentRoom && !QueueRoomRoute(route.Destination)))
            return;

        _activities.RememberActivity(outcome);

        if (route.FollowsInitiator)
        {
            StopWalking();
        }
        else if (route.Destination != _currentRoom)
        {
            Travel.ActivityDestination = route.Destination;
            Travel.WalkInsideOnArrival = route.WalkInside;
        }

        _playerActivity = true;
        autonomy.StartPlayerActivity(outcome, route.Destination);
    }

    private void StartFollowingNpc(CampusSocialOutcome outcome, CampusDeferredCommand? displacedCommand)
    {
        if (_autonomy is not { } autonomy || AutoPlayer || !autonomy.CanStartPlayerActivity(outcome.InitiatorSeat) || autonomy.SelectFollowResponseRoom(outcome.InitiatorSeat, _currentRoom) is not { } destination)
            return;

        // Automatic tasks must release the player before the guided trip reserves them.
        autonomy.TakeManualPlayerControl();
        StopWalking();
        _playerActivity = true;
        autonomy.StartPlayerActivity(outcome, destination, displacedCommand);
    }

    private void FinishPlayerActivity(int actionId, int initiator, IReadOnlyList<int> participants, bool success, int? activityOutcome)
    {
        ClearPlayerGroupLine();

        if (!success && Travel.ActivityDestination is not null)
            StopWalking();

        if (actionId == (int)CampusAction.GatherAround)
            Travel.ActivityDestination = null;

        if (success && actionId == (int)CampusAction.SpecialDoorEncounter)
        {
            int stagingRoom = _world.Location(initiator) is { } leader ? leader.Room : _currentRoom;
            var privateRoom = (int)CampusSpecialDoorRules.PrivateRoom((CampusRoom)stagingRoom);
            BeginSpecialDoorEncounter(new CampusEncounterRequest(actionId, initiator, _details.PlayerSeat, privateRoom, CampusEncounterRoute.Invitation));

            return;
        }

        if (success && actionId is >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter)
        {
            BeginSkipClassActivity(_activities.SkipClassActivity);
            _activities.ClearSkipClass();

            return;
        }

        if (initiator == _details.PlayerSeat && actionId is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GatherAround or (int)CampusAction.GroupEncounter)
            ClearPlayerGroupCall();

        if (success && CampusGroupRules.IsOuting(actionId))
        {
            BeginCompletedGroupOuting(actionId, initiator, participants);

            return;
        }

        if (success && actionId is >= (int)CampusAction.GoHome and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)
        {
            if (initiator != _details.PlayerSeat)
            {
                CompleteStationDeparture(new StationDeparture(actionId, initiator, participants));

                return;
            }

            int stationExitRoom = _autonomy!.PairStationExitRoom(actionId, initiator);
            IReadOnlyList<Vector3> path = _room.Routes.PathToActivityStationExit(PlayerPosition, stationExitRoom, CampusRandom.Draw);

            if (path.Count != 0)
            {
                foreach (int companion in participants)
                    _autonomy.FollowPlayerToStationExit(companion, actionId);

                _activities.QueueDeparture(new StationDeparture(actionId, initiator, participants));
                SetWaypoints(path);
                _hud.Show();
                RefreshHud();

                return;
            }
        }

        if (!success && (actionId == (int)CampusAction.SpecialDoorEncounter || CampusGroupRules.IsOuting(actionId)))
            StopWalking();

        if (success && activityOutcome is { } score && ShowActivityResult(actionId, initiator, score))
            return;

        if (_activityPresentation is not null)
        {
            RevealActivity();

            return;
        }

        _playerActivity = false;

        if (initiator == _details.PlayerSeat && CampusGroupRules.Supports(actionId))
            _hud.Show();

        RefreshHud();
    }

    private void CompleteStationDeparture(StationDeparture departure)
    {
        _autonomy?.ReleaseStationDeparture(departure);
        StopPlayerRunning();
        RefreshHud();

        if (departure.ActionId == (int)CampusAction.GoHome)
        {
            _playerActivity = false;
            Advance(false);
        }
        else
        {
            BeginOuting(departure);
        }
    }

    private void StartPlayerGroup(int actionId)
    {
        if (!CanNavigate || InDoorway)
            return;

        if (actionId == (int)CampusAction.GroupBefriend)
        {
            if (_details.Roster.Count >= MinimumBefriendGroupSize)
                OpenGroupSubject();

            return;
        }

        StartPlayerGroup(actionId, null);
    }

    private void OpenGroupSubject()
    {
        StopWalking();
        StopNpcVoice();
        PauseRoomActors(true);
        _hud.Hide();
        RosterScreen roster = GD.Load<PackedScene>("res://game/scenes/RosterScreen.tscn").Instantiate<RosterScreen>();
        roster.Name = "GroupSubject";
        roster.ConfigureConversationSubjects(seat => seat != _details.PlayerSeat && _details.Roster.ContainsKey(seat));

        roster.CampusTargetSelected += seat =>
        {
            CloseGroupSubject();
            StartPlayerGroup((int)CampusAction.GroupBefriend, seat);
        };

        roster.Closed += CloseGroupSubject;
        _groupSubject = roster;
        AddChild(roster);
        CueRequested?.Invoke(CampusCue.Open);
    }

    private void CloseGroupSubject()
    {
        if (_groupSubject is not { } roster)
            return;

        _groupSubject = null;
        RemoveChild(roster);
        roster.QueueFree();
        PauseRoomActors(false);
        _hud.Show();
        RefreshHud();
    }

    private void StartPlayerGroup(int actionId, int? subject)
    {
        if (!CanNavigate || InDoorway || _autonomy is not { } autonomy)
            return;

        if (autonomy.PreparePlayerGroup(actionId, _currentRoom, Period, subject) is not { } group)
        {
            ShowNotice("No one agreed to join.");

            return;
        }

        StopWalking();
        CueRequested?.Invoke(CampusCue.Confirm);
        _playerActivity = true;

        if (actionId != (int)CampusAction.GroupBefriend)
            _hud.Hide();

        autonomy.StartPlayerGroup(group);
        RefreshHud();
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

    internal Task<CampusRoomView.PreparedRoomArt?>? PrepareEncounterBackdrop(CampusEncounterRequest request, CancellationToken cancellation) => _room.PrepareEncounterBackdrop(request.EncounterRoom, Period == CampusPeriod.Evening, cancellation);

    internal Control EncounterBackdrop(CampusEncounterRequest request, CampusRoomView.PreparedRoomArt? prepared = null)
    {
        CampusRoomView roomView = _room;
        int encounterRoom = request.EncounterRoom;
        bool isEvening = Period == CampusPeriod.Evening;

        if (prepared is not null && prepared.Key == new CampusRoomView.RoomArtKey(encounterRoom, isEvening))
            roomView.CacheBackdropImages(prepared);

        return roomView.CreateEncounterBackdrop(encounterRoom, isEvening);
    }

    private void WalkToFloor(Vector2 position)
    {
        if (!ReadControlAvailability().CanUseRoomControls)
            return;

        IReadOnlyList<Vector3> points = _room.PathToFloor(PlayerPosition, position);

        if (points.Count == 0)
            return;

        _autonomy?.TakeManualPlayerControl();
        StopWalking();
        SetWaypoints(points);
    }

    private void WalkToStatue()
    {
        if (!ReadControlAvailability().CanUseRoomControls)
            return;

        CampusAnchorPath path = _room.PathToStatue(PlayerPosition);

        if (path.Points.Count == 0)
            return;

        _autonomy?.TakeManualPlayerControl();
        StopWalking();
        _statueArrival = path.Pose;
        SetWaypoints(path.Points);
    }

    private bool StartNextLeg()
    {
        int destination = Travel.NextRoom ?? throw new InvalidOperationException("No remaining campus route.");
        CampusDoorPath path = _room.PathToDoor(PlayerPosition, destination);

        if (!Travel.SetDoor(path))
        {
            StopWalking();
            _autonomy?.CancelPlayerActivity();
            ShowNotice("There is no walkable route to that doorway.");

            return false;
        }

        if (_assetWorker is { Busy: false } worker)
            PrepareRoom(worker, DestinationArt(destination));

        SetWaypoints(path.Points);

        return true;
    }

    private void SetWaypoints(IReadOnlyList<Vector3> points)
    {
        Travel.QueueWaypoints(points);
        _avatar?.SetRunning(Travel.ManualMotion.Running);
    }

    private void StopWalking()
    {
        CancelConversationPartner();
        bool wasForced = ForcedTravel;
        FinishDismissal();
        CancelSpecialDoor();
        Travel.ActivityDestination = null;
        _walkingGroupOutingExit = false;

        if (_activities.TakeDeparture() is { } departure)
        {
            _autonomy?.ReleaseStationDeparture(departure);
            _playerActivity = false;
        }

        _clothesArrival = null;
        _clubDeskArrival = null;
        Travel.Stop();

        if (_population.AlternatePlayer is { Appearance.Clothing: not ClothingPreviewState.Dressed })
            _population.ParkPlayer(null);

        _statueArrival = null;
        _hud.SetTarget("");
        StopPlayerRunning();

        if (wasForced)
            RefreshHud();
    }

    private void AdvanceManualTravel(double delta)
    {
        CampusControllerMotion motion = Travel.ManualMotion;
        _avatar?.SetAnimationRate(motion.Rate);

        if (Travel.Walking)
            FollowRoute((float)delta * _world.MovementSpeed(_player, true, motion.Rate));
    }

    private void FollowRoute(float distance)
    {
        Travel.RecheckPath(ReadPlayerLocation());

        while (Travel.Step(ReadPlayerLocation(), distance) is { } step)
        {
            if (step.Yaw is { } yaw)
                _world.FacePlayer(yaw);

            if (TryFinishPursuitOnStep(step.Position))
                return;

            PlayerPosition = step.Position;

            if (step.RemainingDistance is not { } remaining)
                return;

            // DEVIATION: original AAReborn loaded missing room art and avatars on the crossing frame. Wait at the door so the campus keeps ticking during cold reads.
            if (Travel.FinalDoorwaySegment && Travel.NextRoom is { } destination && _assetWorker is { } worker && (PreparingDestination(worker, destination) || _population.WaitingForModels(destination)))
                return;

            distance = remaining;
            Travel.CompleteWaypoint();
        }

        bool arrived = Travel.TakeArrival();

        if (_clothesArrival is { } clothes)
        {
            OpenClothesSelector(clothes);

            return;
        }

        if (_clubDeskArrival is { } clubDesk)
        {
            OpenClubPicker(clubDesk);

            return;
        }

        if (_autonomy?.DoorTrip is not null)
        {
            ArriveAtSpecialDoor();

            return;
        }

        if (_activities.TakeDeparture() is { } departure)
        {
            CompleteStationDeparture(departure);

            return;
        }

        if (_statueArrival is { } statue)
        {
            _statueArrival = null;
            float yaw = Mathf.Atan2(statue.Basis.Z.X, statue.Basis.Z.Z);
            FacePlayer(yaw);
            StopPlayerRunning();
            StopNpcVoice();
            StatueRequested?.Invoke();

            return;
        }

        if (Travel.TakeCrossing() is { } crossing)
        {
            if (!ShowRoom(crossing.Destination, crossing: crossing.ExitFrame))
            {
                StopWalking();
                _autonomy?.CancelPlayerActivity();
                ShowNotice("The original room artwork could not be loaded.");

                return;
            }

            ShowClassmates();

            if (crossing.WalkInside)
            {
                if (_autonomy?.PlanPlayerRoomWalk() is { Count: > 0 } roomWalk)
                {
                    SetWaypoints(roomWalk);
                }
                else
                {
                    Travel.CompleteActivityArrival(_currentRoom);
                    StopPlayerRunning();
                    RefreshHud();
                }

                return;
            }

            arrived = true;
            SetWaypoints(_room.ArrivalPath);

            if (Travel.Walking)
            {
                Travel.BeginArrival();

                return;
            }
        }

        if (Travel.QueuedPursuitSeat is { } queued)
        {
            StartPursuit(queued);
        }
        else if (Travel.PursuitSeat is { } seat)
        {
            if (ReadPursuitTarget(seat) is not { } targetLocation)
            {
                StopWalking();

                return;
            }

            if (targetLocation.Room != _currentRoom)
            {
                if (Travel.DestinationRoom == targetLocation.Room)
                    StartNextLeg();
                else
                    StartPursuit(seat);
            }
            else if (Travel.Approaching)
            {
                FinishApproach(targetLocation.Pose.Origin);
            }
            else
            {
                Travel.ClearRoute();
                ApproachClassmate(targetLocation.Pose.Origin);
            }
        }
        else if (Travel.HasRoute)
        {
            StartNextLeg();
        }
        else if (arrived)
        {
            IReadOnlyList<Vector3> arrivalWaypoints = _room.PathIntoView(PlayerPosition);
            SetWaypoints(arrivalWaypoints);
        }
        else
        {
            StopPlayerRunning();
        }

        if (Travel.CompleteActivityArrival(_currentRoom))
            RefreshHud();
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

    private CampusVoicePlayback? PrepareOverheardVoice(CampusSpeechCue cue)
    {
        if (!_details.Roster.TryGetValue(cue.SpeakerSeat, out RosterMember? speaker))
            return null;

        if (cue.Room == VoiceListenerRoom && VoiceSpeakerRoom(cue.SpeakerSeat) == cue.Room)
            return PrepareNpcVoice(cue, speaker, true);

        Task<PreparedCharacterVoice> duration = CharacterVoice.PrepareClip(Assets.Instance, cue.Clip, VoicePreparation.Duration);
        float pitch = CharacterVoice.PitchScale(speaker);

        return new CampusVoicePlayback(duration, Remaining);

        double Remaining(CampusVoicePlayback playback, double elapsed) => Math.Max(0, (duration.Result.Duration ?? 0) / pitch - elapsed);
    }

    private CampusVoicePlayback? PlayPublicVoiceCue(int speakerSeat, int speakerRoom, CharacterVoiceClip clip)
    {
        if (speakerRoom != VoiceListenerRoom || VoiceSpeakerRoom(speakerSeat) != speakerRoom || !_details.Roster.TryGetValue(speakerSeat, out RosterMember? member))
            return null;

        if (_npcVoices.TryGetValue(speakerSeat, out NpcVoice? voice) && voice.Player.Playing)
            return PlayingVoice(voice.Player);

        if (_groupVoiceSpeakerSeat == speakerSeat && _groupVoice is { Playing: true } groupVoice)
            return PlayingVoice(groupVoice);

        if (_pendingNpcVoices.TryGetValue(speakerSeat, out WeakReference<CampusVoicePlayback>? slot) && slot.TryGetTarget(out CampusVoicePlayback? pending) && pending.IsPendingForOwner?.Invoke() != false)
            return pending;

        if (_groupVoiceSpeakerSeat == speakerSeat && _pendingGroupVoice is { } group && group.IsPendingForOwner?.Invoke() != false)
            return group;

        return PrepareNpcVoice(new CampusSpeechCue(speakerSeat, speakerRoom, clip), member, false);

        static CampusVoicePlayback PlayingVoice(AudioStreamPlayer player)
        {
            return new CampusVoicePlayback(Task.CompletedTask, Remaining);

            double Remaining(CampusVoicePlayback playback, double elapsed) => Math.Max(0, player.Stream.GetLength() - player.GetPlaybackPosition()) / player.PitchScale;
        }
    }

    private CampusVoicePlayback PrepareNpcVoice(CampusSpeechCue cue, RosterMember speaker, bool background)
    {
        Assets assets = Assets.Instance;
        int generation = assets.ClassCacheGeneration;
        Task<PreparedCharacterVoice> prepared = CharacterVoice.PrepareClip(assets, cue.Clip, VoicePreparation.Playback);
        var playback = new CampusVoicePlayback(prepared, Start);
        _pendingNpcVoices[cue.SpeakerSeat] = new WeakReference<CampusVoicePlayback>(playback);

        return playback;

        double Start(CampusVoicePlayback playback, double elapsed)
        {
            PreparedCharacterVoice voice = prepared.Result;
            bool current = _pendingNpcVoices.TryGetValue(cue.SpeakerSeat, out WeakReference<CampusVoicePlayback>? slot) && slot.TryGetTarget(out CampusVoicePlayback? pending) && pending == playback;

            if (current)
                _pendingNpcVoices.Remove(cue.SpeakerSeat);

            if (current && generation == assets.ClassCacheGeneration && cue.Room == VoiceListenerRoom && VoiceSpeakerRoom(cue.SpeakerSeat) == cue.Room && _details.Roster.GetValueOrDefault(cue.SpeakerSeat)?.CharacterId == speaker.CharacterId && voice.Stream is { } stream)
                return PlayNpcLine(cue, stream, background);

            return background ? Math.Max(0, (voice.Duration ?? 0) / CharacterVoice.PitchScale(speaker) - elapsed) : 0;
        }
    }

    private int? VoiceSpeakerRoom(int seat) => seat == _details.PlayerSeat ? _world.PlayerLocation.Room : _world.Location(seat)?.Room;

    private double PlayNpcLine(CampusSpeechCue cue, AudioStream stream, bool background, float offset = 0)
    {
        if (cue.Room != VoiceListenerRoom || !_details.Roster.TryGetValue(cue.SpeakerSeat, out RosterMember? speaker))
            return 0;

        if (!_npcVoices.TryGetValue(cue.SpeakerSeat, out NpcVoice? voice))
        {
            var player = new AudioStreamPlayer
            {
                Name = $"NpcVoice{cue.SpeakerSeat:D2}"
            };

            voice = new NpcVoice(player);
            player.Finished += ReleaseStream;
            _npcVoices.Add(cue.SpeakerSeat, voice);
            AddChild(player);

            void ReleaseStream()
            {
                if (!player.Playing)
                    player.Stream = null;
            }
        }

        voice.Cue = cue;
        voice.Background = background;
        voice.Player.VolumeDb = NpcVoiceVolume(speaker.Personality, background);
        voice.Player.PitchScale = CharacterVoice.PitchScale(speaker);
        voice.Player.Stream = stream;
        voice.Player.Play(offset);

        ShowCampusSubtitle(cue.SpeakerSeat, voice.Player, cue.AboutSeat, new SubtitleSubstitutions
        {
            InitiatorItem = cue.ExchangeItemNames?.InitiatorItem,
            RecipientItem = cue.ExchangeItemNames?.RecipientItem,
            MeetingRoomName = cue.MeetingRoom is { } meetingRoom ? CampusRoomNames.Format(meetingRoom) : null
        });

        return (stream.GetLength() - offset) / voice.Player.PitchScale;
    }

    private static float NpcVoiceVolume(int personality, bool background)
    {
        GameSettings settings = GameSettings.Instance;
        float gain = settings.PersonalityVoiceGain(personality);

        // 4E1610 uses full voice gain; Listen applies to overheard conversations.
        if (background)
            gain *= settings.GetValue("additional", "background_voices_enabled").AsBool() ? OverheardVoiceGain * settings.GetValue("additional", "background_voice_volume").AsSingle() / VolumePercentScale : 0f;

        return settings.ChannelVolumeDb("voice", gain);
    }

    private void ApplyVoiceSettings(string group, string key)
    {
        if (group == "additional" && key == GameSettings.SubtitlesEnabledKey && !GameSettings.Instance.SubtitlesEnabled)
            _speechBubbles?.Clear();

        if (group != "sound" && (group != "additional" || key is not ("background_voices_enabled" or "background_voice_volume")))
            return;

        foreach ((int seat, NpcVoice voice) in _npcVoices)
        {
            if (voice.Player.Playing && (group == "sound" || voice.Background) && _details.Roster.TryGetValue(seat, out RosterMember? speaker))
                voice.Player.VolumeDb = NpcVoiceVolume(speaker.Personality, voice.Background);
        }

        if (group == "sound")
            RefreshGroupVoiceVolume();
    }

    private void DisconnectVoiceSettings()
    {
        GameSettings.Instance.ValueChanged -= ApplyVoiceSettings;

        if (_world is not null)
            _world.ActorMoved -= StopDepartedVoice;

        _pendingNpcVoices.Clear();
        _pendingGroupVoice = null;
    }

    private void StopDepartedVoice(int seat, CampusActorLocation location, bool changedRoom)
    {
        if (!changedRoom)
            return;

        if (location.Room != VoiceListenerRoom)
            StopNpcLine(seat);

        if (_groupVoiceSpeakerSeat == seat && _pendingGroupVoice is not null)
            _pendingGroupVoice = null;
    }

    private void StopNpcLine(int speakerSeat)
    {
        _pendingNpcVoices.Remove(speakerSeat);

        if (_npcVoices.TryGetValue(speakerSeat, out NpcVoice? voice))
        {
            voice.Player.Stop();
            voice.Player.Stream = null;
            _speechBubbles?.Clear(voice.Player);
        }
    }

    private void StopNpcVoice()
    {
        _pendingNpcVoices.Clear();
        _pendingGroupVoice = null;

        foreach (NpcVoice voice in _npcVoices.Values)
        {
            voice.Player.Stop();
            voice.Player.Stream = null;
        }

        _speechBubbles?.Clear();
    }

    private void Advance(bool manual)
    {
        bool forcedTravel = ForcedTravel;
        bool blocked = manual ? !ReadControlAvailability().CanAdvance : _encounterTerminalActive || _terminalRequestPending || _periodTransition is not null || HasActiveEncounter || _goingHome || _map.Visible || _conversation is not null || _groupSubject is not null || (_playerActivity && !forcedTravel);

        if (!CampusEvents.CanAdvance(Period, manual, blocked))
            return;

        // 564290 case 3 plays UI slot12 before requesting the period change.
        if (manual)
            CueRequested?.Invoke(CampusCue.Open);

        // 447D90 evaluates terminal events before the ordinary period request.
        if (TryBeginCalendarEnding())
            return;

        // 566490 requests expiry; 447E50 holds the transition while the controller is occupied.
        if (forcedTravel)
        {
            Travel.DeferAdvance(manual);

            return;
        }

        Travel.ClearAdvanceRequest();
        BeginPeriodTransition();
    }

    private void AdvancePeriodCore()
    {
        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        CampusPeriod nextPeriod = _events.PreparedPeriod ?? NextRequestedPeriod();

        if (nextPeriod == CampusPeriod.Home)
        {
            if (!_events.Prepared)
                PreparePeriodState(nextPeriod);

            _goingHome = true;
            RefreshHud();
            HomeRequested?.Invoke();

            return;
        }

        if (!_events.Prepared)
        {
            using PeriodRoomEntry? entry = PreparePeriodRoom(nextPeriod);

            if (entry is null)
            {
                RefreshHud();

                return;
            }

            PreparePeriodState(nextPeriod);
            ApplyPeriodRoom(nextPeriod, entry);
        }

        _periodClock.ClearSkipClass();
        StartPeriod(nextPeriod);
        RefreshHud();
    }

    private void PreparePeriodState(CampusPeriod nextPeriod, bool retainAutomaticDate = false)
    {
        _periodNewcomerSeat = GameSession.Instance.PrepareCampusPeriod(_details, nextPeriod, _autonomy, retainAutomaticDate);
    }

    private void SetPeriodAppearance(CampusPeriod period)
    {
        _world.SetPeriod(period);

        if (_avatar is { } avatar)
        {
            bool carryingBag = _world.SchoolDay.CarryingBag(_details.PlayerSeat);
            avatar.SetCarryingBag(carryingBag);
        }
    }

    private void ApplyPeriodRoom(CampusPeriod nextPeriod, PeriodRoomEntry entry)
    {
        SetPeriodAppearance(nextPeriod);
        bool deferRoomChange = GameSession.Instance.CollectScheduledRoomChanges(nextPeriod);

        if (entry.Station is { } station)
        {
            station.Attach();
            FinishRoomEntry((int)CampusRoom.Station, null, deferRoomChange: deferRoomChange);
        }
        else if (CampusSchedule.ActivityRoomId(nextPeriod, _details, _player) is { } activityRoom && activityRoom != _currentRoom)
        {
            if (!ShowRoom(activityRoom, deferRoomChange: deferRoomChange))
                ShowNotice("The original activity room could not be loaded.");
        }
        else if (nextPeriod == CampusPeriod.Evening)
        {
            ShowRoom(_currentRoom, true);
        }

        GameSession.Instance.PlaceCampusPeriod(_world, _autonomy, nextPeriod, entry.Station is not null);
        _actor.Transform = _world.PlayerLocation.Pose;
        ShowClassmates();
        _autonomy?.RefreshAutoPlayerPose();
    }

    private PeriodRoomEntry? PreparePeriodRoom(CampusPeriod period)
    {
        if (!GameSession.RequiresSundayStation(_details.Weekday, period))
            return new PeriodRoomEntry(null);

        if (_room.PrepareRoomForEntry((int)CampusRoom.Station, true) is { } station)
            return new PeriodRoomEntry(station);

        ShowNotice("The original station could not be loaded.");

        return null;
    }

    private void RefreshHud()
    {
        SetMeta("period", (int)Period);
        bool forcedTravel = ForcedTravel;
        _controls.Refresh(_hud, ReadControlAvailability(), Period, forcedTravel);
        _room.SetHotspotsVisible(!forcedTravel);
        _room.RefreshClothesControl();
    }

    private sealed record NpcVoice(AudioStreamPlayer Player)
    {
        internal CampusSpeechCue Cue { get; set; }

        internal bool Background { get; set; }
    }

    private sealed record PeriodRoomEntry(CampusRoomView.PreparedRoomEntry? Station) : IDisposable
    {
        public void Dispose()
        {
            Station?.Dispose();
        }
    }
}