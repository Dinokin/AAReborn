using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;
using AAReborn.Storage.Saves;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Ui.Menus;

namespace AAReborn.Ui.Campus;

internal enum CampusCue
{
    Open = 0,
    Confirm = 1,
    Back = 2
}

public partial class CampusScreen : Control
{
    private const int MinimumRoomRoutePoints = 2;
    private const int MinimumBefriendGroupSize = 3;
    private const int LastPrivateRosterRoom = 60;
    private const double PursuitRefreshSeconds = 0.25;
    private const float ApproachTolerance = 0.01f;
    private const float RouteDirectionTolerance = 0.001f;
    private const float VolumePercentScale = 100f;
    private const float ClassmateClearance = CampusMotion.ConversationDistance;
    private sealed record NpcVoice(AudioStreamPlayer Player)
    {
        internal bool Background
        {
            get; set;
        }
    }

    private readonly Queue<int> _route = new();
    private readonly Queue<Vector3> _waypoints = new();
    private ClassData _details = null!;
    private RosterMember _player = null!;
    private CampusRoomView _room = null!;
    private CampusHud _hud = null!;
    private CampusMap _map = null!;
    private CampusPopulation _population = null!;
    private CampusWorld _world = null!;
    private CampusAutonomy? _autonomy;
    private CampusConversation? _conversation;
    private RosterScreen? _groupSubject;
    private readonly Dictionary<int, NpcVoice> _npcVoices = [];
    private readonly Node3D _actor = new()
    {
        Name = "Player"
    };
    private CampusAvatar? _avatar;
    private CampusPeriod _period = CampusPeriod.BeforeClass;
    private bool _resumeScheduledResult;
    private int _currentRoom = (int)CampusRoom.Station;
    private string? _crossing;
    private Transform3D? _statueArrival;
    private int? _pursuitTargetSeat;
    private int? _queuedPursuitSeat;
    private bool _approachingClassmate;
    private Vector3 _approachGoal;
    private double _pursuitRefresh;
    private double _timeInPeriod;
    private bool _arriving;
    private bool _goingHome;
    private bool _playerActivity;
    private int? _activityTravelDestination;
    private bool _travelAdvanceRequested;
    private StationDeparture? _stationDeparture;

    internal event Action? HomeRequested;
    internal event Action<CampusPeriod>? PeriodStarted;
    internal event Action<string>? NoticeRequested;
    internal event Action? RosterRequested;
    internal event Action? StatueRequested;
    internal event Action<CampusCue>? CueRequested;
    internal event Action<IReadOnlyList<CampusEncounterRequest>>? EncountersRequested;
    internal event Action<CampusEncounterRequest, CampusEncounterInterruptionResult>? EncounterInterruptionResolved;
    internal bool RoomAvailable
    {
        get; private set;
    }

    internal void Configure(ClassData details, RosterMember player, int? pregnancyExpulsion = null, ClassSaveResume? resume = null)
    {
        _details = details;
        _player = player;
        _initialPregnancyExpulsion = pregnancyExpulsion;
        _period = resume?.Period ?? CampusPeriod.BeforeClass;
        _resumeScheduledResult = resume?.ScheduledResultShown == true;
        ResetPeriodClock();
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
            _assetWorker = new CampusAssetWorker(assets);

        if (_preparingDeparture)
        {
            SetProcessInput(false);
            SetProcessUnhandledInput(false);

            return;
        }

        InitializeCampus();
    }

    private void InitializeCampus()
    {
        var session = GameSession.Instance;
        session.AauMemberRemoved += QueueModuleMemberRemoval;
        session.AauPlayerChanged += QueueModulePlayerSwitch;
        TreeExiting += DisconnectModuleRoster;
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

        _population = new CampusPopulation
        {
            Name = "Classmates",
            Visible = false,
            DeferVisibleAvatarAssembly = _preparingDeparture
        };
        AddChild(_population);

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
        _map.Closed += () =>
        {
            CueRequested?.Invoke(CampusCue.Back);
            PauseRoomActors(false);
            _controls.MapClosed();
            RefreshHud();
        };

        RoomAvailable = ShowRoom((int)CampusRoom.Station);
        if (RoomAvailable)
        {
            if (_initialPregnancyExpulsion is null)
                GameSession.Instance.Modules?.ChangeTimingPeriod(_details, _period);

            _world = new CampusWorld(_details, _room.Routes, _room.ClassmateSpawns, new(() => Assets.Instance.Personalities, GameSettings.CampusPlayerSpeedMultiplier));
            _population.Configure(_details, _world);
            session.Social.SchoolDay = _world.SchoolDay;
            _world.SchoolDay.RoomEntered += (seat, room) => session.Modules?.EnterTimingRoom(seat, room);
            _world.SchoolDay.HomePlaced += (seat, room) => session.Modules?.SetTimingRoom(seat, room);
            _world.Initialize(new(_currentRoom, _actor.Transform));
            if (_initialPregnancyExpulsion is null && _period == CampusPeriod.BeforeClass && _details.Weekday != DayOfWeek.Sunday)
            {
                _world.BeginMorning(
                    GameSession.Instance.Social,
                    CampusSocialState.Draw,
                    _currentRoom,
                    _actor.Position);
            }
            else if (_initialPregnancyExpulsion is null && _period == CampusPeriod.BeforeClass)
            {
                _world.BeginSunday(
                    GameSession.Instance.Social,
                    CampusSocialState.Draw,
                    _currentRoom,
                    _actor.Position);
            }

            ShowClassmates();
            _autonomy = new CampusAutonomy(
                _details,
                _world,
                session.Social,
                new CampusAutonomyCallbacks(ReadPlayerLocation, PlayerArrived, _population.GestureDuration, CampusSocialState.Draw));
            _autonomy.ManualPlayerMotion = () => _avatar?.ControllerMotion ?? new CampusControllerMotion(false, false, 1f);
            _autonomy.SpeechStarted += (seat, room, stream) =>
            {
                PlayNpcLine(
                    seat,
                    room,
                    stream,
                    background: true);
            };
            _autonomy.PublicVoiceStarted += (seat, room, stream) =>
            {
                PlayNpcLine(
                    seat,
                    room,
                    stream,
                    background: false);
            };
            _autonomy.SpeechStopped += StopNpcLine;
            _ambienceSocial = GameSession.Instance.Social;
            _ambienceSocial.AmbienceCategorySource = ReadAmbienceCategory;
            _autonomy.SpecialNoticeRemovalRequested += QueueSpecialRemoval;
            _autonomy.PlayerSpecialAttackRequested = OpenPlayerSpecialAttack;
            _autonomy.NpcSpecialAttackCompleted += QueueNpcSpecialAttack;
            _autonomy.PlayerPregnancyRevealRequested = OpenPlayerPregnancyReveal;
            _autonomy.EncounterTerminalAllowed = CanCommitEncounterTerminal;
            _autonomy.PlayerEffortRequested += StartEffortPrompt;
            _autonomy.PlayerActivityFinished += FinishPlayerActivity;
            _autonomy.PlayerActivityResultRequested += PresentPlayerActivityResult;
            _autonomy.AutomaticDateReturnRequested += PresentAutomaticDateReturn;
            _autonomy.PlayerEncounterGroupFall = StartPlayerEncounterGroupFall;
            _autonomy.PlayerEncounterGroupCost = SpendPlayerEncounterGroupCost;
            _autonomy.StartPlayerGroupEncounterApproach = StartPlayerGroupEncounterApproach;
            _autonomy.PlayerGroupEncounterApproachCancelled = CancelPlayerGroupEncounterApproach;
            _autonomy.PlayerGroupLineStarted += ShowPlayerGroupLine;
            _autonomy.PlayerGroupCall = PlayPlayerGroupCall;
            _autonomy.EncountersReady += RequestEncounters;
            _autonomy.PlayerPrompt = OpenIncomingConversation;
            _autonomy.ClubMembershipChanged += ChangeClub;
            _autonomy.PublicSlapPrompt = OpenPublicSlap;
            _autonomy.ManualInterventionPrompt = OpenManualIntervention;
            _autonomy.ManualInterventionCancelled += CancelManualIntervention;
            _autonomy.CanAskPlayerToJoinGroup = CanOpenIncomingGroup;
            _autonomy.OpenIncomingGroup = OpenIncomingGroup;
            _autonomy.MovePlayerForGroup = MovePlayerForGroup;
            _autonomy.ContinuePlayerGroupStationExit = ContinuePlayerGroupStationExit;
            _autonomy.PlayerGroupTravelExpired += StopWalking;
            try
            {
                _avatar = TakePreparedPlayer() is { } prepared
                    ? CampusAvatar.Build(prepared, outdoorShoes: true)
                    : CampusAvatar.Build(_player, CharacterAppearanceState.Uniform, outdoorShoes: true);
                _actor.AddChild(_avatar);
                _avatar.SetRoomFootwear((int)CampusRoom.Station);
                global::AAReborn.Characters.Rendering.LowDetail.CampusAvatar playerAvatar = _avatar;
                bool carryingBag = _world.SchoolDay.CarryingBag(_details.PlayerSeat);
                playerAvatar.SetCarryingBag(carryingBag);
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
            {
                string playerModelWarning = $"Could not load the campus player model. {error.Message}";
                GD.PushWarning(playerModelWarning);
                ShowNotice("The selected player's campus model could not be loaded.");
            }

            if (_period != CampusPeriod.BeforeClass)
                ApplyPeriodRoom(_period);

            if (session.Modules is { } timingModules)
            {
                foreach (var (seat, location) in _world.Locations)
                    timingModules.SetTimingRoom(seat, location.Room);
            }
            if (_period != CampusPeriod.BeforeClass && !CampusSchedule.IsFreeTime(_period))
                ResumeScheduledPeriod(_resumeScheduledResult);
        }
        else
        {
            _actor.Free();
        }

        SyncAutoPlayerControl();
        RefreshHud();
        if (GameSession.Instance.Modules is { } modules)
        {
            var moduleSocial = GameSession.Instance.Social;
            modules.ConnectPlayerTarget(ReadModulePlayerTarget, SetModulePlayerTarget);
            modules.ConnectWorldConversation(ReadModulePlayerDestination, SetModuleConversationGust);
            moduleSocial.AauRosterMemberChanged += UpdateModuleMember;
            TreeExiting += DisconnectModulePlayerTarget;

            void DisconnectModulePlayerTarget()
            {
                modules.DisconnectPlayerTarget(SetModulePlayerTarget);
                modules.DisconnectWorldConversation(ReadModulePlayerDestination);
                moduleSocial.AauRosterMemberChanged -= UpdateModuleMember;
            }
        }

        void DisconnectModuleRoster()
        {
            session.AauMemberRemoved -= QueueModuleMemberRemoval;
            session.AauPlayerChanged -= QueueModulePlayerSwitch;
        }
    }

    private void UpdateModuleMember(int seat, RosterMember member)
    {
        if (_details.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
            return;

        _details.Roster[seat] = member;
        if (seat == _details.PlayerSeat)
            _player = member;
        if (seat == _selectedRoomSeat)
            ShowTarget(seat);
    }

    internal CampusRosterStatus ReadRosterStatus(int seat)
    {
        if (_world.Location(seat) is not { } location)
            return new(false, false);

        bool isAtHome = location.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome;
        bool isPrivateRoom = location.Room is >= (int)CampusRoom.Karaoke and <= LastPrivateRosterRoom;
        bool track = seat != _details.PlayerSeat && !isPrivateRoom;

        return new(isAtHome, track);
    }

    internal void SelectRosterTarget(int seat)
    {
        if (!CanNavigate || !ReadRosterStatus(seat).CanTrack)
        {
            return;
        }

        if (InDoorway)
        {
            _queuedPursuitSeat = seat;
            ShowTarget(seat);
        }
        else
        {
            StartPursuit(seat);
        }
    }

    internal void RestoreRosterFocus()
    {
        _hud.RestoreRosterFocus();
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
        if (HandleEncounterTerminalInput(input))
        {
            return;
        }

        if (HandleScheduledInput(input))
        {
            return;
        }

        if (_clubPicker is not null && (input.IsActionPressed("menu_back") || input.IsActionPressed("ui_cancel") && !Title.IsQuitShortcut(input)))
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

        if (_groupSubject is null || !input.IsActionPressed("menu_back"))
        {
            return;
        }

        GetViewport().SetInputAsHandled();
        CloseGroupSubject();
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_specialDoorTrip is not null && input.IsActionPressed("menu_back"))
        {
            StopWalking();
            RefreshHud();
            GetViewport().SetInputAsHandled();

            return;
        }
        if (!CanNavigate || _map.Visible || InDoorway)
        {
            return;
        }

        if (input is InputEventKey { Pressed: true, Echo: false, Keycode: Key.M })
        {
            OpenMap();
        }
        else if (input.IsActionPressed("menu_back") && _waypoints.Count > 0)
        {
            StopWalking();
        }
        else
        {
            return;
        }

        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (_preparingDeparture)
        {
            WarmDeparture();

            return;
        }

        WarmCampusAssets();
        if (ProcessEncounterTerminal(delta))
        {
            return;
        }

        if (TryBeginCalendarEnding())
        {
            return;
        }

        SwitchModulePlayerWhenIdle();
        SyncAutoPlayerControl();
        if (_clubPicker is not null)
        {
            if (AutoPlayer)
                CloseClubPicker();

            return;
        }
        if (ProcessClothes(delta))
        {
            return;
        }
        if (ProcessScheduledPeriod(delta))
        {
            return;
        }

        if (HasActiveEncounter)
        {
            TickEncounterWorld(delta);

            return;
        }
        UpdateCampusMusic(delta);
        if (!RoomAvailable || _map.Visible || _goingHome || _groupSubject is not null)
        {
            return;
        }

        if (TryLaunchModuleEncounter())
            return;

        bool periodExpired = TickPeriodClock(delta);
        TickCampusSimulation(delta);
        // The native campus controller keeps its clock running while ordinary dialogue is open.
        if (_conversation is not null)
        {
            return;
        }

        if (ProcessActivityPresentation(delta) || ProcessSkipClassActivity(delta) || ProcessIncomingGroup(delta) || ProcessEffortPrompt(delta) || ProcessFight(delta) || ProcessOuting(delta) ||
            ProcessActivityResult(delta))
        {
            return;
        }

        if (!CanProcess() || _conversation is not null || _incomingGroup is not null)
        {
            return;
        }

        if (!AutoPlayer && _autonomy?.ManualPlayerFollowingActivity != true)
        {
            RefreshPursuit(delta);
            float playerRate = _world.PlayerAnimationRate(_player);
            _avatar?.SetAnimationRate(playerRate);
            if (_waypoints.Count > 0)
            {
                float travelDistance = (float)delta * _world.MovementSpeed(_player, running: true, playerRate);
                FollowRoute(travelDistance);
            }
        }
        if (_conversation is not null)
        {
            return;
        }

        UpdateClassmateRing();

        if (periodExpired || _travelAdvanceRequested)
        {
            Advance(false);
        }
    }

    private readonly CampusUi _controls = new();

    private bool CanNavigate => ReadControlAvailability().CanNavigate;

    private bool ForcedTravel
    {
        get
        {
            return _dismissalDestination is not null || _activityTravelDestination is not null || _stationDeparture is not null ||
                _walkingGroupOutingExit || _autonomy?.ManualPlayerFollowingActivity == true;
        }
    }

    private CampusControlAvailability ReadControlAvailability()
    {
        bool ready = RoomAvailable && CampusSchedule.IsFreeTime(_period) && !_goingHome;
        bool forcedTravel = ForcedTravel;
        bool manual = !AutoPlayer && !forcedTravel && _autonomy?.IsPlayerSlapRecovering != true;
        var locks = CampusControlLock.None;
        if (_encounterTerminalActive || _periodTransition is not null || HasActiveEncounter || _conversation is not null || _groupSubject is not null || _playerActivity && !forcedTravel)
            locks |= CampusControlLock.Event;

        if (_map?.Visible == true)
            locks |= CampusControlLock.Modal;

        if (InDoorway)
            locks |= CampusControlLock.PlayerAction;

        return new(ready, manual, locks);
    }

    private bool InDoorway
    {
        get
        {
            return _arriving || _pursuitTargetSeat is null && IsFinalDoorwaySegment;
        }
    }

    private bool IsFinalDoorwaySegment => _crossing is not null && _waypoints.Count == 1;

    private void UpdateClassmateRing()
    {
        // Native 55C0B0 shows an availability circle for the selected NPC only.
        if (!CanNavigate || InDoorway)
        {
            _population.MarkClassmate(null);

            return;
        }

        int? selectedSeat = SelectedRoomClassmate();
        if (selectedSeat is not { } seat ||
            _world.Location(seat) is not { } location || location.Room != _currentRoom)
        {
            _population.MarkClassmate(null);

            return;
        }
        var ring = _autonomy?.InterruptiblePartner(seat, _currentRoom) is not null ? CampusRing.Busy :
            _autonomy?.CanStartPlayerConversation(seat) == false ? CampusRing.Unavailable : CampusRing.Available;
        _population.MarkClassmate(seat, ring);
    }

    private void OpenMap()
    {
        if (!ReadControlAvailability().CanOpenMap)
        {
            return;
        }

        _map.Open(
            _currentRoom,
            destination => _room.Routes.GetRoute(_currentRoom, destination).Count > 0,
            room => GameSession.Instance.Social.HasRoomReservation(_details.PlayerSeat, room));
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
        {
            return;
        }

        if (_room.Routes.GetRoute(_currentRoom, destination).Count < MinimumRoomRoutePoints)
        {
            return;
        }

        _autonomy?.TakeManualPlayerControl();
        if (!QueueRoomRoute(destination))
        {
            return;
        }

        if (_map.Visible)
        {
            _map.Close();
            PauseRoomActors(false);
            CueRequested?.Invoke(CampusCue.Confirm);
            RefreshHud();
        }

        _autonomy?.CheckFollowerDestination(destination);
    }

    private bool QueueRoomRoute(int destination)
    {
        var path = _room.Routes.GetRoute(_currentRoom, destination);
        if (path.Count < MinimumRoomRoutePoints)
        {
            return false;
        }

        StopWalking();
        for (int roomIndex = 1; roomIndex < path.Count; roomIndex++)
        {
            _route.Enqueue(path[roomIndex]);
        }

        return StartNextLeg();
    }

    private void StartPursuit(int seat)
    {
        if (_world.Location(seat) is not { } targetLocation)
        {
            return;
        }

        if (targetLocation.Room != _currentRoom && _room.Routes.GetRoute(_currentRoom, targetLocation.Room).Count < MinimumRoomRoutePoints)
        {
            ShowNotice("There is no walkable route to that classmate.");

            return;
        }
        _autonomy?.TakeManualPlayerControl();

        if (targetLocation.Room == _currentRoom)
        {
            StopWalking();
        }
        else if (!QueueRoomRoute(targetLocation.Room))
        {
            ShowNotice("There is no walkable route to that classmate.");

            return;
        }

        _pursuitTargetSeat = seat;
        _pursuitRefresh = PursuitRefreshSeconds;
        SelectRoomClassmate(seat);
        if (targetLocation.Room == _currentRoom)
        {
            ApproachClassmate(targetLocation.Pose.Origin);
        }
    }

    private void ShowTarget(int seat)
    {
        var member = _details.Roster[seat];
        global::AAReborn.Ui.Campus.CampusHud campusHud = _hud;
        string targetName = $"{member.Family} {member.Given}";
        campusHud.SetTarget(targetName);
    }

    private void ApproachClassmate(Vector3 targetPosition)
    {
        var path = _room.PathToClassmate(_actor.Position, targetPosition);
        if (path.Count == 0)
        {
            if (_pursuitTargetSeat is { } seat && _autonomy?.IsChangingRooms(seat) == true)
            {
                _waypoints.Clear();
                _approachingClassmate = true;
                _approachGoal = targetPosition;
                _avatar?.SetWalking(false);

                return;
            }

            StopWalking();
            ShowNotice("There is no walkable route to that classmate.");

            return;
        }

        _approachingClassmate = true;
        _approachGoal = targetPosition;
        if (_actor.Position.DistanceTo(targetPosition) <= ClassmateClearance)
            FinishApproach(targetPosition);
        else
            SetWaypoints(path);
    }

    private void RefreshPursuit(double delta)
    {
        // Finish the last doorway segment before automatically rerouting. Manual input can replace it.
        if (_pursuitTargetSeat is not { } seat || _arriving || IsFinalDoorwaySegment ||
            _world.Location(seat) is not { } targetLocation)
        {
            return;
        }
        // Native 559330 tests the current target position during movement,
        // not just at the end of the previously queued route.
        if (targetLocation.Room == _currentRoom && _actor.Position.DistanceTo(targetLocation.Pose.Origin) <= ClassmateClearance)
        {
            FinishApproach(targetLocation.Pose.Origin);

            return;
        }
        _pursuitRefresh -= delta;
        if (_pursuitRefresh > 0)
        {
            return;
        }

        _pursuitRefresh = PursuitRefreshSeconds;
        int plannedDestinationRoom = _route.Count > 0 ? _route.Last() : _currentRoom;
        if (targetLocation.Room != plannedDestinationRoom)
        {
            StartPursuit(seat);
        }
        else if (_approachingClassmate && !_approachGoal.IsEqualApprox(targetLocation.Pose.Origin))
        {
            _waypoints.Clear();
            ApproachClassmate(targetLocation.Pose.Origin);
        }
    }

    private void FinishApproach(Vector3 targetPosition)
    {
        int? targetSeat = _pursuitTargetSeat;
        if (targetSeat.HasValue && _actor.Position.DistanceTo(targetPosition) > ClassmateClearance + ApproachTolerance)
        {
            ApproachClassmate(targetPosition);

            return;
        }
        var facing = targetPosition - _actor.Position;
        if (facing.X != 0 || facing.Z != 0)
        {
            var actor = _actor;
            float yaw = Mathf.Atan2(facing.X, facing.Z);
            actor.Rotation = new Vector3(0, yaw, 0);
        }

        _waypoints.Clear();
        _avatar?.SetWalking(false);
        _pursuitTargetSeat = null;
        _approachingClassmate = false;
        if (targetSeat is { } partner)
        {
            if (CompletePlayerGroupEncounterApproach(partner))
            {
                return;
            }

            OpenConversation(partner);
        }
    }

    private bool TryFinishPursuitOnStep(Vector3 stepEnd)
    {
        if (!_approachingClassmate || _pursuitTargetSeat is not { } seat ||
            _world.Location(seat) is not { } target || target.Room != _currentRoom)
            return false;

        // 559330 measures contact against the live target instead of the sampled route goal.
        var step = stepEnd - _actor.Position;
        var toTarget = target.Pose.Origin - _actor.Position;
        float projection = toTarget.Dot(step);
        if (projection <= 0)
            return false;

        float stepLengthSquared = step.LengthSquared();
        float discriminant = projection * projection - stepLengthSquared * (toTarget.LengthSquared() - ClassmateClearance * ClassmateClearance);
        if (discriminant < 0)
            return false;

        float fraction = (projection - Mathf.Sqrt(discriminant)) / stepLengthSquared;
        if (fraction > 1)
            return false;

        _actor.Position = _actor.Position.Lerp(stepEnd, Mathf.Max(0, fraction));
        FinishApproach(target.Pose.Origin);

        return true;
    }

    private bool TrySelectClassmate(Vector2 position)
    {
        if (!CanNavigate || _map.Visible || InDoorway || ClassmateAt(position) is not { } seat || _autonomy?.IsLunchWithdrawn(seat) == true)
        {
            return false;
        }

        StartPursuit(seat);

        return true;
    }

    private int? ClassmateAt(Vector2 position)
    {
        var bounds = new Rect2(Vector2.Zero, _room.Size);
        if (!bounds.HasPoint(position) || _room.PointerRay(position) is not { } ray)
        {
            return null;
        }

        float nearest = _avatar?.PickDistance(ray.Origin, ray.Direction) ?? float.PositiveInfinity;

        return _population.PickVisibleClassmate(ray.Origin, ray.Direction, nearest);
    }

    private bool OpenIncomingConversation(int seat, NpcPlan plan)
    {
        if (_map.Visible || InDoorway || _pursuitTargetSeat is not null ||
            (_waypoints.Count > 0 && GameSettings.Instance.GetValue("additional", "disable_npc_to_pc_interruption").AsBool()))
        {
            return false;
        }

        return OpenConversation(seat, plan);
    }

    private bool OpenConversation(
        int partnerSeat,
        NpcPlan? incoming = null,
        CampusConversation.FightReply? fightResult = null,
        CampusConversation.DoorReply? initialReply = null,
        bool publicSlap = false,
        int? encounterEndingResult = null,
        CampusSocialOutcome? homeContinuation = null,
        int? dateReturnOutcome = null,
        int? dateInitiatorSeat = null)
    {
        if (!CanNavigate || _world.Location(partnerSeat) is not { } partner ||
            partner.Room != _currentRoom && initialReply is null && encounterEndingResult is null)
        {
            return false;
        }

        int? interruptedPartner = null;
        if (incoming is null && fightResult is null && initialReply is null && encounterEndingResult is null && homeContinuation is null && _autonomy?.CanStartPlayerConversation(partnerSeat) == false)
        {
            interruptedPartner = _autonomy.InterruptiblePartner(partnerSeat, _currentRoom);
            if (interruptedPartner is null)
            {
                ShowNotice("That classmate is busy.");

                return false;
            }
        }

        bool ordinaryGreeting = !publicSlap && interruptedPartner is null && incoming is null && fightResult is null && initialReply is null && encounterEndingResult is null && homeContinuation is null;
        bool manualPromisedDate = ordinaryGreeting && _autonomy!.IsPromisedDateContact(_details.PlayerSeat, partnerSeat);
        bool isPromisedDate = manualPromisedDate || incoming is { Action: (int)CampusAction.PromisedDate };
        var greetingContext = ordinaryGreeting && !manualPromisedDate ? _autonomy!.BeginManualGreetingContact(partnerSeat) : null;
        if (manualPromisedDate)
        {
            _autonomy!.BeginManualPromisedDateContact(partnerSeat);
        }

        _population.MarkClassmate(null);
        StopWalking();
        StopNpcVoice();
        var towardPartner = partner.Pose.Origin - _actor.Position;
        if (partner.Room == _currentRoom && (towardPartner.X != 0 || towardPartner.Z != 0))
        {
            float partnerYaw = Mathf.Atan2(towardPartner.X, towardPartner.Z);
            _actor.Rotation = new Vector3(0, partnerYaw, 0);
        }

        if (interruptedPartner is null && !publicSlap)
        {
            var towardPlayer = _actor.Position - partner.Pose.Origin;
            if (partner.Room == _currentRoom && (towardPlayer.X != 0 || towardPlayer.Z != 0))
            {
                float playerYaw = Mathf.Atan2(towardPlayer.X, towardPlayer.Z);
                var facing = new Basis(Vector3.Up, playerYaw);
                var partnerPose = new Transform3D(facing, partner.Pose.Origin);
                _world.Move(partnerSeat, _currentRoom, partnerPose);
            }
        }

        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        var social = GameSession.Instance.Social;
        int roomOccupants = _autonomy!.RoomOccupants(_currentRoom);

        bool CanMeetInRoom(int destinationRoom)
        {
            var route = _room.Routes.GetRoute(_currentRoom, destinationRoom);

            return route.Count > 0;
        }

        void RequestCue(CampusCue cue)
        {
            CueRequested?.Invoke(cue);
        }

        _conversation = new CampusConversation
        {
            Name = "Conversation",
            RoomId = _currentRoom,
            Period = _period,
            RoomOccupants = roomOccupants,
            CanMeetInRoom = CanMeetInRoom,
            FightResult = fightResult,
            InitialReply = initialReply,
            EntryBackdrop = initialReply?.Encounter is { } entryEncounter ? EncounterBackdrop(entryEncounter) : null,
            HomeContinuation = homeContinuation,
            EncounterEndingResult = encounterEndingResult,
            IsPromisedDate = isPromisedDate,
            DateInitiatorSeat = isPromisedDate ? dateInitiatorSeat ?? (manualPromisedDate ? _details.PlayerSeat : partnerSeat) : null,
            DateReturnOutcomeTier = dateReturnOutcome,
            GreetingContext = greetingContext,
            PartnerAppearance = _world.SchoolDay.Appearance(partnerSeat),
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
            var interruptedEncounter = _autonomy.BeginPlayerEncounterInterruption(partnerSeat, interruptedPartnerSeat);
            _conversation.ConfigureInterruption(interruptedPartnerSeat, interruptedEncounter);
        }

        _conversation.ThreeCharacterEncounterStarted += BeginThreeCharacterEncounter;
        _conversation.Closed += CloseConversation;
        _conversation.ActionResolved += ApplyConversationAction;
        _conversation.ReplyStarted += StartPairedGesture;
        _conversation.CueRequested += RequestCue;
        _conversation.GreetingStartledConsumed += () => _autonomy!.ConsumeGreetingStartled(partnerSeat);
        _conversation.GustReactionRequested += BeginGustReaction;
        _hud.Hide();
        PauseRoomActors(true);
        _conversation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_conversation);
        RefreshSimulationReservations();

        return true;
    }

    private void CloseConversation()
    {
        if (_conversation is not { } conversation)
        {
            return;
        }

        StopPairedGesture();
        conversation.EndOrdinaryAauConversation();
        _conversation = null;
        if (conversation.InterruptedEncounter is { } cancelledEncounter && conversation.EncounterResult is null)
        {
            _autonomy?.CancelPlayerEncounterInterruption(cancelledEncounter);
        }

        if (conversation.ResolvedInterruptionPartner is { } interruptedPartnerSeat)
        {
            _autonomy?.CompleteInterruption(conversation.PartnerSeat, interruptedPartnerSeat);
        }

        if (conversation.CompletedDate)
        {
            _autonomy?.CompletePromisedDateReturn(conversation.PartnerSeat);
        }
        else if (!conversation.DepartingDate && !CloseManualIntervention(conversation) && !ClosePublicSlap(conversation) && !CloseManualFight(conversation))
        {
            if (conversation.Outcome is { Action: (int)CampusAction.Fight, Response: (int)CampusResponse.Accepted } && conversation.Outcome.RecipientSeat == _details.PlayerSeat)
                _autonomy?.RetireManualConversation(conversation.PartnerSeat);
            else
                _autonomy?.ReleasePlayerPrompt(conversation.PartnerSeat);
        }

        if (conversation.GreetingContext is not null)
        {
            _autonomy?.CompleteManualGreeting(conversation.PartnerSeat);
        }

        RemoveChild(conversation);
        conversation.QueueFree();
        PauseRoomActors(false);
        if (conversation.GustReaction)
        {
            _avatar?.PlayGesture(CampusGesture.FightFall);
        }
        RefreshSimulationReservations();
        _hud.SetTarget("");
        _hud.Show();
        if (conversation.EncounterResult is { } encounterResult && conversation.InterruptedEncounter is { } interruptedEncounter)
        {
            var social = GameSession.Instance.Social;
            social.ApplyEncounterInterruption(encounterResult, interruptedEncounter);
            _autonomy?.CompletePlayerEncounterInterruption(encounterResult);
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

        if (conversation.InitialReply?.Encounter is { } doorEncounter)
        {
            BeginSpecialDoorEncounter(doorEncounter);
        }
        else if (conversation.Outcome is { } terminal && GameSession.Instance.Social.GetEncounterRequest(terminal, _currentRoom) is { } terminalEncounter)
        {
            CampusEncounterRequest[] requests = [terminalEncounter];
            RequestEncounters(requests);
        }
        else if (conversation.Outcome is { Response: (int)CampusResponse.Accepted } acceptedOutcome)
        {
            {
                switch (acceptedOutcome.Action)
                {
                    case (int)CampusAction.RecruitToClub:
                        if (acceptedOutcome.InitiatorSeat == _details.PlayerSeat)
                            ChangeClub(acceptedOutcome.RecipientSeat, _details.Roster[acceptedOutcome.InitiatorSeat].Club);

                        break;
                    case (int)CampusAction.Fight:
                        StartFight(acceptedOutcome);
                        break;
                    case (int)CampusAction.FollowMe when acceptedOutcome.RecipientSeat == _details.PlayerSeat:
                        StartFollowingNpc(acceptedOutcome, conversation.DisplacedCommand);
                        break;
                    case >= (int)CampusAction.Caress and <= (int)CampusAction.Touch:
                    case (int)CampusAction.RequestKiss:
                    case (int)CampusAction.RequestHug:
                        break;
                    default:
                        if (!HandleIncomingReaction(acceptedOutcome) && _autonomy?.ExecutePlayerOrder(acceptedOutcome) != true)
                        {
                            StartPlayerActivity(acceptedOutcome);
                        }
                        break;
                }
            }
        }
        RefreshSimulationReservations();
        RefreshHud();
    }

    private void ApplyConversationAction(CampusSocialOutcome outcome)
    {
        ApplyConversationCost(outcome);
        // 458D70 updates the manual recipient's club before the reply effects.
        if (outcome is { Action: (int)CampusAction.RecruitToClub, Response: (int)CampusResponse.Accepted } && outcome.RecipientSeat == _details.PlayerSeat)
            ChangeClub(outcome.RecipientSeat, _details.Roster[outcome.InitiatorSeat].Club);
    }

    private void ChangeClub(int seat, int club)
    {
        var member = _details.Roster[seat] with
        {
            Club = club
        };
        if (GameSession.Instance.SetMember(seat, member))
        {
            _details.Roster[seat] = member;
            if (seat == _details.PlayerSeat)
                _player = member;
        }
    }

    private void StartPlayerActivity(CampusSocialOutcome outcome)
    {
        if (_autonomy is not { } autonomy || outcome.Action == SpecialDoorEncounterAction && AutoPlayer)
        {
            return;
        }

        int partner = outcome.InitiatorSeat == _details.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        int destinationRoom = outcome.Action switch
        {
            (int)CampusAction.SkipClass => (int)CampusRoom.Rooftop,
            (int)CampusAction.SkipClassWithEncounter or (int)CampusAction.SkipClassSurpriseEncounter => (int)CampusRoom.Infirmary,
            _ => autonomy.PairDestination(outcome.Action, outcome.InitiatorSeat, _currentRoom),
        };
        bool followsInitiator = autonomy.ManualPlayerFollowsInvitation(outcome);
        if (destinationRoom < 0 || !autonomy.CanStartPlayerActivity(partner) ||
            (!followsInitiator && destinationRoom != _currentRoom && !QueueRoomRoute(destinationRoom)))
        {
            return;
        }

        if (outcome.Action is (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)
        {
            _homeActivityOutcome = outcome;
        }
        else if (outcome.Action is >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter)
        {
            _skipClassOutcome = outcome;
        }
        if (followsInitiator)
            StopWalking();
        else if (destinationRoom != _currentRoom)
            _activityTravelDestination = destinationRoom;

        _playerActivity = true;
        autonomy.StartPlayerActivity(outcome, destinationRoom);
    }

    private void StartFollowingNpc(CampusSocialOutcome outcome, CampusDeferredCommand? displacedCommand)
    {
        if (_autonomy is not { } autonomy || AutoPlayer || !autonomy.CanStartPlayerActivity(outcome.InitiatorSeat) ||
            autonomy.SelectFollowResponseRoom(outcome.InitiatorSeat, _currentRoom) is not { } destination)
        {
            return;
        }

        // Automatic tasks must release the player before the guided trip reserves them.
        autonomy.TakeManualPlayerControl();
        StopWalking();
        _playerActivity = true;
        autonomy.StartPlayerActivity(outcome, destination, displacedCommand);
    }

    private void FinishPlayerActivity(
        int actionId,
        int initiator,
        IReadOnlyList<int> participants,
        bool success,
        int? activityOutcome)
    {
        ClearPlayerGroupLine();
        if (!success && _activityTravelDestination is not null)
            StopWalking();
        if (actionId == (int)CampusAction.GatherAround)
            _activityTravelDestination = null;

        if (success && actionId == SpecialDoorEncounterAction)
        {
            int stagingRoom = _world.Location(initiator) is { } leader ? leader.Room : _currentRoom;
            int privateRoom = (int)CampusSpecialDoorRules.PrivateRoom((CampusRoom)stagingRoom);
            BeginSpecialDoorEncounter(new(actionId, initiator, _details.PlayerSeat, privateRoom, CampusEncounterRoute.Invitation));

            return;
        }
        if (success && actionId is >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter)
        {
            BeginSkipClassActivity(_skipClassOutcome!);
            _skipClassOutcome = null;

            return;
        }
        if (initiator == _details.PlayerSeat && actionId is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke or (int)CampusAction.GroupEncounter)
        {
            ClearPlayerGroupCall();
        }

        if (success && CampusGroupRules.IsOuting(actionId))
        {
            BeginCompletedGroupOuting(actionId, initiator, participants);

            return;
        }
        if (success && actionId is >= (int)CampusAction.GoHome and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)
        {
            if (initiator != _details.PlayerSeat)
            {
                CompleteStationDeparture(new(actionId, initiator, participants));

                return;
            }

            int stationExitRoom = _autonomy!.PairStationExitRoom(actionId, initiator);
            const int variant = 0;
            var path = _room.Routes.PathToStationExit(_actor.Position, stationExitRoom, variant);
            if (path.Count != 0)
            {
                foreach (int companion in participants)
                {
                    _autonomy.FollowPlayerToStationExit(companion, actionId);
                }

                _stationDeparture = new(actionId, initiator, participants);
                SetWaypoints(path);
                _hud.Show();
                RefreshHud();

                return;
            }
        }
        if (!success && (actionId == SpecialDoorEncounterAction || CampusGroupRules.IsOuting(actionId)))
            StopWalking();

        if (success && activityOutcome is { } score && ShowActivityResult(actionId, initiator, score))
        {
            return;
        }

        if (_activityPresentation is not null)
        {
            RevealActivity();

            return;
        }
        _playerActivity = false;
        if (initiator == _details.PlayerSeat && CampusGroupRules.SupportsPlayer(actionId))
            _hud.Show();

        RefreshHud();
    }

    private void CompleteStationDeparture(StationDeparture departure)
    {
        _avatar?.SetWalking(false);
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
        {
            return;
        }

        if (actionId == (int)CampusAction.GroupBefriend)
        {
            if (_details.Roster.Count >= MinimumBefriendGroupSize)
            {
                OpenGroupSubject();
            }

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
        var roster = GD.Load<PackedScene>("res://game/scenes/RosterScreen.tscn").Instantiate<RosterScreen>();
        roster.Name = "GroupSubject";
        roster.ConfigureConversationSubjects(
            seat => seat != _details.PlayerSeat && _details.Roster.ContainsKey(seat));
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
        {
            return;
        }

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
        {
            return;
        }

        if (autonomy.PreparePlayerGroup(
            actionId,
            _currentRoom,
            _period,
            subject) is not { } group)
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
        if (EncountersRequested is { } open)
        {
            open(encounters);
        }
        else if (encounters.Any(
            pair => pair.InitiatorSeat == _details.PlayerSeat || pair.RecipientSeat == _details.PlayerSeat))
        {
            ShowNotice("This encounter scene is unavailable.");
        }
    }

    internal void ShowNotice(string message)
    {
        NoticeRequested?.Invoke(message);
    }

    internal Control EncounterBackdrop(CampusEncounterRequest request)
    {
        global::AAReborn.Ui.Campus.CampusRoomView roomView = _room;
        int encounterRoom = request.EncounterRoom;
        bool isEvening = _period == CampusPeriod.Evening;

        return roomView.CreateEncounterBackdrop(
            encounterRoom,
            isEvening,
            request.InitiatorSeat,
            request.RecipientSeat);
    }

    private void WalkToFloor(Vector2 position)
    {
        if (!CanNavigate || _map.Visible || InDoorway)
        {
            return;
        }

        var points = _room.PathToFloor(_actor.Position, position);
        if (points.Count == 0)
        {
            return;
        }

        _autonomy?.TakeManualPlayerControl();
        StopWalking();
        SetWaypoints(points);
    }

    private void WalkToStatue()
    {
        if (!CanNavigate || _map.Visible || InDoorway)
        {
            return;
        }

        var path = _room.PathToStatue(_actor.Position);
        if (path.Points.Count == 0)
        {
            return;
        }

        _autonomy?.TakeManualPlayerControl();
        StopWalking();
        _statueArrival = path.Pose;
        SetWaypoints(path.Points);
    }

    private bool StartNextLeg()
    {
        var startPosition = _actor.Position;
        int destination = _route.Peek();
        var path = _room.PathToDoor(startPosition, destination);
        _crossing = path.ExitFrame;
        if (path.Points.Count == 0 || _crossing is null)
        {
            StopWalking();
            _autonomy?.CancelPlayerActivity();
            ShowNotice("There is no walkable route to that doorway.");

            return false;
        }
        SetWaypoints(path.Points);

        return true;
    }

    private void SetWaypoints(IReadOnlyList<Vector3> points)
    {
        foreach (var point in points)
        {
            _waypoints.Enqueue(point);
        }

        if (_avatar is { } avatar)
        {
            bool running = points.Count > 0;
            avatar.SetRunning(running);
        }
    }

    private void StopWalking()
    {
        bool wasForced = ForcedTravel;
        FinishDismissal();
        CancelSpecialDoor();
        _activityTravelDestination = null;
        _walkingGroupOutingExit = false;
        if (_stationDeparture is not null)
        {
            _stationDeparture = null;
            _playerActivity = false;
        }
        _clothesArrival = null;
        _clubDeskArrival = null;
        _route.Clear();
        _waypoints.Clear();
        _crossing = null;
        _statueArrival = null;
        _pursuitTargetSeat = null;
        _queuedPursuitSeat = null;
        _approachingClassmate = false;
        _arriving = false;
        _hud.SetTarget("");
        _avatar?.SetWalking(false);
        if (wasForced)
            RefreshHud();
    }

    private void FollowRoute(float distance)
    {
        _room.Routes.UpdatePath(_currentRoom, _actor.Position, _waypoints);
        while (_waypoints.TryPeek(out var waypoint))
        {
            var waypointOffset = waypoint - _actor.Position;
            float horizontalDistance = new Vector2(waypointOffset.X, waypointOffset.Z).Length();
            if (horizontalDistance > RouteDirectionTolerance)
            {
                var actor = _actor;
                float yaw = Mathf.Atan2(waypointOffset.X, waypointOffset.Z);
                actor.Rotation = new Vector3(0, yaw, 0);
            }

            bool reachedWaypoint = distance >= horizontalDistance;
            var nextPosition = waypoint;
            if (!reachedWaypoint)
            {
                nextPosition = _actor.Position.Lerp(waypoint, distance / horizontalDistance);
                if (_room.FloorHeight(nextPosition) is { } height)
                    nextPosition.Y = height;
            }

            if (TryFinishPursuitOnStep(nextPosition))
                return;

            _actor.Position = nextPosition;
            if (!reachedWaypoint)
                return;

            distance -= horizontalDistance;
            _waypoints.Dequeue();
        }

        bool arrived = _arriving;
        _arriving = false;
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
        if (_specialDoorTrip is not null)
        {
            ArriveAtSpecialDoor();

            return;
        }
        if (_stationDeparture is { } departure)
        {
            _stationDeparture = null;
            CompleteStationDeparture(departure);

            return;
        }
        if (_statueArrival is { } statue)
        {
            _statueArrival = null;
            var actor = _actor;
            float yaw = Mathf.Atan2(statue.Basis.Z.X, statue.Basis.Z.Z);
            actor.Rotation = new Vector3(0, yaw, 0);
            _avatar?.SetWalking(false);
            StopNpcVoice();
            StatueRequested?.Invoke();

            return;
        }
        if (_crossing is { } exit)
        {
            _crossing = null;
            int destination = _route.Dequeue();
            if (!ShowRoom(destination, crossing: exit))
            {
                StopWalking();
                _autonomy?.CancelPlayerActivity();
                ShowNotice("The original room artwork could not be loaded.");

                return;
            }
            ShowClassmates();
            arrived = true;
            SetWaypoints(_room.ArrivalPath);
            if (_waypoints.Count > 0)
            {
                _arriving = true;

                return;
            }
        }
        if (_queuedPursuitSeat is { } queued)
        {
            StartPursuit(queued);
        }
        else if (_pursuitTargetSeat is { } seat && _world.Location(seat) is { } targetLocation)
        {
            if (targetLocation.Room != _currentRoom)
            {
                if (_route.Count > 0 && _route.Last() == targetLocation.Room)
                {
                    StartNextLeg();
                }
                else
                {
                    StartPursuit(seat);
                }
            }
            else if (_approachingClassmate)
            {
                FinishApproach(targetLocation.Pose.Origin);
            }
            else
            {
                _route.Clear();
                ApproachClassmate(targetLocation.Pose.Origin);
            }
        }
        else if (_route.Count > 0)
        {
            StartNextLeg();
        }
        else if (arrived)
        {
            global::System.Collections.Generic.IReadOnlyList<global::Godot.Vector3> arrivalWaypoints = _room.PathIntoView(_actor.Position);
            SetWaypoints(arrivalWaypoints);
        }
        else
        {
            _avatar?.SetWalking(false);
        }

        if (_activityTravelDestination == _currentRoom && _route.Count == 0 && _waypoints.Count == 0)
        {
            _activityTravelDestination = null;
            RefreshHud();
        }
    }

    private bool ShowRoom(int roomId, bool? evening = null, string? crossing = null)
    {
        var roomView = _room;
        bool showEvening = evening ?? _period == CampusPeriod.Evening;
        if (!roomView.ShowRoom(roomId, showEvening, crossing))
        {
            return false;
        }

        if (roomId != _currentRoom)
        {
            StopNpcVoice();
        }

        var transform = crossing is null && roomId == _currentRoom && _actor.GetParent() is not null
            ? _actor.Transform : _room.SpawnTransform;
        _actor.GetParent()?.RemoveChild(_actor);
        _actor.Transform = transform;
        _room.ActorRoot!.AddChild(_actor);
        _currentRoom = roomId;
        _avatar?.SetRoomFootwear(roomId);
        if (_population.ConfiguredSchoolDay is { } schoolDay)
        {
            schoolDay.EnterRoom(_details.PlayerSeat, roomId);
            RefreshPlayerAppearance();
            if (_avatar is { } avatar)
            {
                bool carryingBag = schoolDay.CarryingBag(_details.PlayerSeat);
                avatar.SetCarryingBag(carryingBag);
            }
        }
        SetMeta("room_id", roomId);
        _room.RefreshClothesControl();
        if (_dismissalDestination == roomId)
        {
            // GetOut completes on room entry, before the arrival path finishes (5A8670).
            FinishDismissal();
        }
        if (ForcedTravel)
        {
            _room.SetHotspotsVisible(false);
        }

        return true;
    }

    private void ShowClassmates()
    {
        _population.ShowRoom(_currentRoom, _room.ActorRoot!);
    }

    private void PauseRoomActors(bool paused)
    {
        if (paused)
        {
            _population.MarkClassmate(null);
        }

        _room.ActorRoot!.ProcessMode = paused ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
    }

    private void PlayNpcLine(
        int speakerSeat,
        int speakerRoom,
        AudioStream stream,
        bool background)
    {
        var settings = GameSettings.Instance;
        if (speakerRoom != _currentRoom || background && !settings.GetValue("additional", "background_voices_enabled").AsBool() ||
            !_details.Roster.TryGetValue(speakerSeat, out var speaker))
        {
            return;
        }

        if (!_npcVoices.TryGetValue(speakerSeat, out var voice))
        {
            var player = new AudioStreamPlayer
            {
                Name = $"NpcVoice{speakerSeat:D2}"
            };
            voice = new(player);
            _npcVoices.Add(speakerSeat, voice);
            AddChild(player);
        }

        voice.Background = background;
        voice.Player.VolumeDb = NpcVoiceVolume(speaker.Personality, background);
        voice.Player.Stream = stream;
        voice.Player.Play();
    }

    private static float NpcVoiceVolume(int personality, bool background)
    {
        var settings = GameSettings.Instance;
        float gain = settings.PersonalityVoiceGain(personality);
        // 4E1610 uses full voice gain; Listen applies to overheard conversations.
        if (background)
            gain *= settings.GetValue("additional", "background_voices_enabled").AsBool() ? settings.GetValue("additional", "background_voice_volume").AsSingle() / VolumePercentScale : 0f;

        return settings.ChannelVolumeDb("voice", gain);
    }

    private void ApplyVoiceSettings(string group, string key)
    {
        if (group != "sound" && (group != "additional" || key is not ("background_voices_enabled" or "background_voice_volume")))
            return;

        foreach (var (seat, voice) in _npcVoices)
        {
            if (voice.Player.Playing && _details.Roster.TryGetValue(seat, out var speaker))
                voice.Player.VolumeDb = NpcVoiceVolume(speaker.Personality, voice.Background);
        }

        if (group == "sound")
            RefreshGroupVoiceVolume();
    }

    private void DisconnectVoiceSettings()
    {
        GameSettings.Instance.ValueChanged -= ApplyVoiceSettings;
    }

    private void StopNpcLine(int speakerSeat)
    {
        if (_npcVoices.TryGetValue(speakerSeat, out var voice))
            voice.Player.Stop();
    }

    private void StopNpcVoice()
    {
        foreach (var voice in _npcVoices.Values)
            voice.Player.Stop();
    }

    private void Advance(bool manual)
    {
        bool forcedTravel = ForcedTravel;
        if (_encounterTerminalActive || _terminalRequestPending || _periodTransition is not null || HasActiveEncounter || _goingHome || _map.Visible || _conversation is not null || _groupSubject is not null || _playerActivity && !forcedTravel ||
            (manual && !CampusSchedule.IsFreeTime(_period)))
        {
            return;
        }
        // 564290 case 3 plays UI slot12 before requesting the period change.
        if (manual)
        {
            CueRequested?.Invoke(CampusCue.Open);
        }

        // 447D90 evaluates terminal events before the ordinary period request.
        if (TryBeginCalendarEnding())
            return;

        // 566490 requests expiry; 447E50 holds the transition while the controller is occupied.
        if (forcedTravel)
        {
            _travelAdvanceRequested |= manual;

            return;
        }

        bool manualAdvance = manual || _travelAdvanceRequested;
        _travelAdvanceRequested = false;
        BeginPeriodTransition(manualAdvance);
    }

    private void AdvancePeriodCore(bool manual)
    {
        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        var nextPeriod = _events.PreparedPeriod ?? NextRequestedPeriod();
        if (!_events.Prepared)
        {
            PreparePeriodState(nextPeriod);
        }

        if (nextPeriod == CampusPeriod.Home)
        {
            _goingHome = true;
            RefreshHud();
            HomeRequested?.Invoke();

            return;
        }

        if (!_events.Prepared)
        {
            ApplyPeriodRoom(nextPeriod);
        }

        _skipClassNextPeriod = null;
        StartPeriod(nextPeriod);
        RefreshHud();
    }

    private void PreparePeriodState(CampusPeriod nextPeriod, bool retainAutomaticDate = false)
    {
        // 448000 advances the clock before calling settlement at 55EF10.
        GameSession.Instance.Modules?.ChangeTimingPeriod(_details, nextPeriod);
        int[] loadedSeats = _details.Roster.Keys.ToArray();
        GameSession.Instance.Social.SettlePeriod(nextPeriod, _details.Weekday, loadedSeats);
        _periodNewcomerSeat = nextPeriod is CampusPeriod.BeforeClass or CampusPeriod.Home
            ? -1 : GameSession.Instance.Social.SelectNewcomer(CampusSocialState.Draw);
        _autonomy?.Reset(retainAutomaticDate);
    }

    private void ApplyPeriodRoom(CampusPeriod nextPeriod)
    {
        _world.SetPeriod(nextPeriod);
        if (_avatar is { } avatar)
        {
            bool carryingBag = _world.SchoolDay.CarryingBag(_details.PlayerSeat);
            avatar.SetCarryingBag(carryingBag);
        }
        if (_details.Weekday == DayOfWeek.Sunday && nextPeriod == CampusPeriod.Evening)
        {
            // 55DAA0 resets Sunday attendance at period8. Date returnees
            // bypass that lottery; the manual player always returns to station.
            if (!ShowRoom((int)CampusRoom.Station, evening: true))
            {
                ShowNotice("The original station could not be loaded.");

                return;
            }
            if (_world.HasSundayDateReturn && _world.SundayDateStationPose(_details.PlayerSeat) is { } stationPose)
                _actor.Transform = stationPose;

            _world.BeginSundayEvening(
                GameSession.Instance.Social,
                CampusSocialState.Draw,
                _currentRoom,
                _actor.Position);
            _autonomy?.InitializeLunchWithdrawal(nextPeriod);
            ShowClassmates();
            RefreshAutoPlayerPopulationPose();

            return;
        }
        if (CampusSchedule.ActivityRoomId(nextPeriod, _details, _player) is { } activityRoom && activityRoom != _currentRoom)
        {
            if (!ShowRoom(activityRoom))
            {
                ShowNotice("The original activity room could not be loaded.");
            }
        }
        else if (nextPeriod == CampusPeriod.Evening)
        {
            ShowRoom(_currentRoom, true);
        }

        _world.ApplyPeriod(nextPeriod, _currentRoom, _actor.Position);
        if (_skipClassPlayerPosition is { } preserved)
        {
            _actor.Position = preserved;
            _skipClassPlayerPosition = null;
        }
        _autonomy?.InitializeLunchWithdrawal(nextPeriod);
        ShowClassmates();
        RefreshAutoPlayerPopulationPose();
    }

    private void RefreshHud()
    {
        SetMeta("period", (int)_period);
        bool forcedTravel = ForcedTravel;
        _controls.Refresh(_hud, ReadControlAvailability(), _period, forcedTravel);
        _room.SetHotspotsVisible(!forcedTravel);
        _room.RefreshClothesControl();
    }
}
