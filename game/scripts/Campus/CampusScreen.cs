using Godot;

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
    private const int FunOutingExitRoom = 41;
    private const int MealOutingExitRoom = 42;
    private const double PursuitRefreshSeconds = 0.25;
    private const float ApproachTolerance = 0.01f;
    private const float RouteDirectionTolerance = 0.001f;
    private const float VolumePercentScale = 100f;
    private const float MutedVolumeDb = -100;
    private const float ClassmateClearance = CampusMotion.ConversationDistance;
    private readonly Queue<int> _route = new();
    private readonly Queue<Vector3> _waypoints = new();
    private ClassData _details = null!;
    private RosterMember _player = null!;
    private CampusRoomView _room = null!;
    private CampusHud _hud = null!;
    private CampusMap _map = null!;
    private CampusPopulation _population = null!;
    private CampusAutonomy? _autonomy;
    private CampusConversation? _conversation;
    private RosterScreen? _groupSubject;
    private readonly Dictionary<int, AudioStreamPlayer> _npcVoices = [];
    private readonly Node3D _actor = new()
    {
        Name = "Player"
    };
    private CampusAvatar? _avatar;
    private CampusPeriod _period = CampusPeriod.BeforeClass;
    private int _currentRoom = (int)CampusRoom.Station;
    private string? _crossing;
    private Transform3D? _statueArrival;
    private int? _pursuitSeat;
    private int? _queuedSeat;
    private bool _approachingClassmate;
    private Vector3 _approachGoal;
    private double _pursuitRefresh;
    private double _timeInPeriod;
    private bool _arriving;
    private bool _goingHome;
    private bool _playerActivity;
    private StationDeparture? _stationDeparture;

    internal event Action? HomeRequested;
    internal event Action? RosterRequested;
    internal event Action? StatueRequested;
    internal event Action<CampusCue>? CueRequested;
    internal event Action<IReadOnlyList<CampusEncounterRequest>>? EncountersRequested;
    internal event Action<CampusEncounterRequest, CampusEncounterInterruptionResult>? EncounterInterruptionResolved;
    internal bool RoomAvailable
    {
        get; private set;
    }

    internal void Configure(ClassData details, RosterMember player, int? pregnancyExpulsion = null)
    {
        _details = details;
        _player = player;
        _initialPregnancyExpulsion = pregnancyExpulsion;
        ResetPeriodClock();
    }

    public override void _Ready()
    {
        GameSettings.Instance.ValueChanged += ApplyEncounterBackgroundSettings;
        _room = new CampusRoomView
        {
            Name = "Room",
            MouseFilter = MouseFilterEnum.Pass
        };
        AddChild(_room);
        _room.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _room.DoorSelected += WalkTo;
        _room.SpecialDoorSelected += WalkToSpecialDoor;
        _room.HasFollower = () => CanNavigate && _autonomy?.PlayerFollower is not null;
        _room.FloorSelected += WalkToFloor;
        _room.StatueSelected += WalkToStatue;
        _room.ClothesSelected += WalkToClothes;
        _room.CanChangeClothes = CanChangeClothes;
        _room.ClassmatePressed = TrySelectClassmate;

        _population = new CampusPopulation
        {
            Name = "Classmates",
            Visible = false
        };
        AddChild(_population);

        _hud = new CampusHud
        {
            Name = "HUD"
        };
        _hud.Configure(_details.Weekday, _details.Roster.Count);
        _hud.MapRequested += OpenMap;
        _hud.AdvanceRequested += () => Advance(true);
        _hud.RosterRequested += () =>
        {
            StopNpcVoice();
            RosterRequested?.Invoke();
        };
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
            RefreshHud();
            _hud.RestoreMapFocus();
        };

        RoomAvailable = ShowRoom((int)CampusRoom.Station);
        if (RoomAvailable)
        {
            _population.Configure(
                _details,
                _room,
                _currentRoom,
                _actor.Position);
            if (_initialPregnancyExpulsion is null && _details.Weekday != DayOfWeek.Sunday)
            {
                _population.BeginMorning(
                    ClassSaves.Instance.Social,
                    CampusSocialState.Draw,
                    _currentRoom,
                    _actor.Position);
            }
            else if (_initialPregnancyExpulsion is null)
            {
                _population.BeginSunday(
                    ClassSaves.Instance.Social,
                    CampusSocialState.Draw,
                    _currentRoom,
                    _actor.Position);
            }

            ShowClassmates();
            _autonomy = new CampusAutonomy(
                _details,
                _population,
                _room,
                ClassSaves.Instance.Social,
                () => new CampusActorLocation(_currentRoom, _actor.Transform),
                room => _currentRoom == room && _route.Count == 0 && _waypoints.Count == 0,
                CampusSocialState.Draw);
            _autonomy.ManualPlayerMotion = () => _avatar?.ControllerMotion ?? new CampusControllerMotion(false, false, 1f);
            _autonomy.SpeechStarted += (seat, room, stream) =>
            {
                PlayNpcLine(
                    seat,
                    room,
                    stream,
                    background: true);
            };
            _autonomy.EscapeVoiceStarted += (seat, room, stream) =>
            {
                PlayNpcLine(
                    seat,
                    room,
                    stream,
                    background: false);
            };
            _autonomy.SpeechStopped += StopNpcLine;
            _ambienceSocial = ClassSaves.Instance.Social;
            _ambienceSocial.AmbienceCategorySource = ReadAmbienceCategory;
            _autonomy.SpecialNoticeRemovalRequested += QueueSpecialRemoval;
            _autonomy.PlayerSpecialAttackRequested = OpenPlayerSpecialAttack;
            _autonomy.NpcSpecialAttackCompleted += QueueNpcSpecialAttack;
            _autonomy.PlayerPregnancyRevealRequested = OpenPlayerPregnancyReveal;
            _autonomy.EncounterTerminalAllowed = CanCommitEncounterTerminal;
            _autonomy.PlayerEffortRequested += StartEffortPrompt;
            _autonomy.PlayerActivityFinished += FinishPlayerActivity;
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
            _autonomy.PlayerGroupTravelExpired += StopWalking;
            try
            {
                _avatar = CampusAvatar.Build(_player, outdoorShoes: true);
                _actor.AddChild(_avatar);
                _avatar.SetRoomFootwear((int)CampusRoom.Station);
                global::CampusAvatar receiverAvatar = _avatar;
                bool computedCarrying = _population.SchoolDay.CarryingBag(_details.PlayerSeat);
                receiverAvatar.SetCarryingBag(computedCarrying);
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
            {
                string computedMessage = $"Could not load the campus player model. {error.Message}";
                GD.PushWarning(computedMessage);
                _hud.ShowNotice("The selected player's campus model could not be loaded.");
            }
        }
        else
        {
            _actor.Free();
        }

        SyncAutoPlayerControl();
        RefreshHud();
    }

    internal CampusRosterStatus ReadRosterStatus(int seat)
    {
        if (!_population.TryGetLocation(seat, out var location))
            return new(false, false);

        bool home = location.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome;
        bool privateRoom = location.Room is >= (int)CampusRoom.Karaoke and <= LastPrivateRosterRoom;
        bool track = seat != _details.PlayerSeat && !privateRoom;

        return new(home, track);
    }

    internal void SelectRosterTarget(int seat)
    {
        if (!CanNavigate || !ReadRosterStatus(seat).CanTrack)
        {
            return;
        }

        if (InDoorway)
        {
            _queuedSeat = seat;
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
        if (_specialDoorTrip is { Request: null } && input.IsActionPressed("menu_back"))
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
        if (ProcessEncounterTerminal(delta))
        {
            return;
        }

        if (TryBeginCalendarEnding())
        {
            return;
        }

        SyncAutoPlayerControl();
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

        if (!AutoPlayer)
        {
            RefreshPursuit(delta);
            float playerRate = CampusMotion.PlayerAnimationRate(_player);
            _avatar?.SetAnimationRate(playerRate);
            if (_waypoints.Count > 0)
            {
                float computedDistance = (float)delta * CampusMotion.MovementSpeed(_player, running: true, playerRate);
                FollowRoute(computedDistance);
            }
        }
        if (_conversation is not null)
        {
            return;
        }

        UpdateClassmateRing();

        if (periodExpired || _dismissalAdvanceRequested)
        {
            Advance(false);
        }
    }

    private bool CanNavigate
    {
        get
        {
            return !AutoPlayer && _dismissalDestination is null && _autonomy?.IsPlayerSlapRecovering != true && CanUseCampusControls;
        }
    }

    private bool CanUseCampusControls
    {
        get
        {
            return !_encounterTerminalActive && _periodTransition is null && !HasActiveEncounter && RoomAvailable && CampusSchedule.IsFreeTime(_period) && !_goingHome &&
                _conversation is null && _groupSubject is null && !_playerActivity;
        }
    }

    private bool InDoorway
    {
        get
        {
            return _arriving || (_crossing is not null && _waypoints.Count == 1);
        }
    }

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
            !_population.TryGetLocation(seat, out var location) || location.Room != _currentRoom)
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
        if (!CanNavigate || InDoorway)
        {
            return;
        }

        _map.Open(
            _currentRoom,
            destination => _room.GetRoute(_currentRoom, destination).Count > 0);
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

        if (_room.GetRoute(_currentRoom, destination).Count < MinimumRoomRoutePoints)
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
    }

    private bool QueueRoomRoute(int destination)
    {
        var path = _room.GetRoute(_currentRoom, destination);
        if (path.Count < MinimumRoomRoutePoints)
        {
            return false;
        }

        StopWalking();
        for (int i = 1; i < path.Count; i++)
        {
            _route.Enqueue(path[i]);
        }

        return StartNextLeg();
    }

    private void StartPursuit(int seat)
    {
        if (!_population.TryGetLocation(seat, out var target))
        {
            return;
        }

        if (target.Room != _currentRoom && _room.GetRoute(_currentRoom, target.Room).Count < MinimumRoomRoutePoints)
        {
            _hud.ShowNotice("There is no walkable route to that classmate.");

            return;
        }
        _autonomy?.TakeManualPlayerControl();
        if (target.Room == _currentRoom)
        {
            StopWalking();
        }
        else if (!QueueRoomRoute(target.Room))
        {
            _hud.ShowNotice("There is no walkable route to that classmate.");

            return;
        }

        _pursuitSeat = seat;
        _selectedRoomSeat = seat;
        _pursuitRefresh = PursuitRefreshSeconds;
        ShowTarget(seat);
        if (target.Room == _currentRoom)
        {
            ApproachClassmate(target.Pose.Origin);
        }
    }

    private void ShowTarget(int seat)
    {
        var member = _details.Roster[seat];
        global::CampusHud receiverHud = _hud;
        string computedName = $"{member.Family} {member.Given}";
        receiverHud.SetTarget(computedName);
    }

    private void ApproachClassmate(Vector3 target)
    {
        var path = _room.PathToClassmate(_actor.Position, target);
        if (path.Count == 0)
        {
            if (_pursuitSeat is { } seat && _autonomy?.IsChangingRooms(seat) == true)
            {
                _hud.ShowNotice("");
                _waypoints.Clear();
                _approachingClassmate = true;
                _approachGoal = target;
                _avatar?.SetWalking(false);

                return;
            }

            StopWalking();
            _hud.ShowNotice("There is no walkable route to that classmate.");

            return;
        }

        _hud.ShowNotice("");
        // Keep the path's corners and stop short on the final unobstructed leg.
        for (int index = 0; index < path.Count - 1; index++)
        {
            _waypoints.Enqueue(path[index]);
        }

        var previous = path.Count > 1 ? path[^2] : _actor.Position;
        global::Godot.Vector3 computedStart = previous;
        global::Godot.Vector3 computedEnd = path[^1];
        float distance = HorizontalDistance(computedStart, computedEnd);
        if (distance > ClassmateClearance)
        {
            global::System.Collections.Generic.Queue<global::Godot.Vector3> receiverWaypoints = _waypoints;
            var segmentStart = previous;
            var segmentEnd = path[^1];
            float approachWeight = 1 - ClassmateClearance / distance;
            global::Godot.Vector3 computedItem = segmentStart.Lerp(segmentEnd, approachWeight);
            receiverWaypoints.Enqueue(computedItem);
        }

        _approachingClassmate = true;
        _approachGoal = target;
        if (_avatar is { } avatar)
        {
            bool running = _waypoints.Count > 0;
            avatar.SetRunning(running);
        }
        if (_waypoints.Count == 0)
        {
            FinishApproach(target);
        }
    }

    private void RefreshPursuit(double delta)
    {
        // Finish the selected doorway leg before routing toward a moving classmate again.
        if (_pursuitSeat is not { } seat || InDoorway ||
            !_population.TryGetLocation(seat, out var target))
        {
            return;
        }
        // Native 559330 tests the current target position during movement,
        // not just at the end of the previously queued route.
        if (target.Room == _currentRoom && _actor.Position.DistanceTo(target.Pose.Origin) <= ClassmateClearance)
        {
            FinishApproach(target.Pose.Origin);

            return;
        }
        _pursuitRefresh -= delta;
        if (_pursuitRefresh > 0)
        {
            return;
        }

        _pursuitRefresh = PursuitRefreshSeconds;
        int plannedRoom = _route.Count > 0 ? _route.Last() : _currentRoom;
        if (target.Room != plannedRoom)
        {
            StartPursuit(seat);
        }
        else if (_approachingClassmate && !_approachGoal.IsEqualApprox(target.Pose.Origin))
        {
            _waypoints.Clear();
            ApproachClassmate(target.Pose.Origin);
        }
    }

    private void FinishApproach(Vector3 target)
    {
        int? seat = _pursuitSeat;
        if (seat.HasValue && HorizontalDistance(_actor.Position, target) > ClassmateClearance + ApproachTolerance)
        {
            ApproachClassmate(target);

            return;
        }
        var facing = target - _actor.Position;
        if (facing.X != 0 || facing.Z != 0)
        {
            var actor = _actor;
            float yaw = Mathf.Atan2(facing.X, facing.Z);
            actor.Rotation = new Vector3(0, yaw, 0);
        }

        _pursuitSeat = null;
        _approachingClassmate = false;
        _avatar?.SetWalking(false);
        if (seat is { } partner)
        {
            if (CompletePlayerGroupEncounterApproach(partner))
            {
                return;
            }

            OpenConversation(partner);
        }
    }

    private static float HorizontalDistance(Vector3 start, Vector3 end)
    {
        float horizontalOffset = end.X - start.X;
        float depthOffset = end.Z - start.Z;

        return new Vector2(horizontalOffset, depthOffset).Length();
    }

    private bool TrySelectClassmate(Vector2 position)
    {
        if (!CanNavigate || _map.Visible || InDoorway || ClassmateAt(position) is not { } seat)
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
        if (_map.Visible || InDoorway || _pursuitSeat is not null ||
            (_waypoints.Count > 0 && GameSettings.Instance.GetValue("additional", "disable_npc_to_pc_interruption").AsBool()))
        {
            return false;
        }

        return OpenConversation(seat, plan);
    }

    private bool OpenConversation(
        int seat,
        NpcPlan? incoming = null,
        bool? fightWon = null,
        CampusSocialOutcome? initialReply = null,
        bool publicSlap = false,
        int? encounterEndingResult = null,
        CampusSocialOutcome? homeContinuation = null,
        int? dateReturnOutcome = null,
        int? dateInitiatorSeat = null)
    {
        if (!CanNavigate || !_population.TryGetLocation(seat, out var partner) ||
            partner.Room != _currentRoom && initialReply is null && encounterEndingResult is null)
        {
            return false;
        }

        int? interruptedPartner = null;
        if (incoming is null && fightWon is null && initialReply is null && encounterEndingResult is null && homeContinuation is null && _autonomy?.CanStartPlayerConversation(seat) == false)
        {
            interruptedPartner = _autonomy.InterruptiblePartner(seat, _currentRoom);
            if (interruptedPartner is null)
            {
                _hud.ShowNotice("That classmate is busy.");

                return false;
            }
        }

        bool ordinaryGreeting = !publicSlap && interruptedPartner is null && incoming is null && fightWon is null && initialReply is null && encounterEndingResult is null && homeContinuation is null;
        bool manualPromisedDate = ordinaryGreeting && _autonomy!.IsPromisedDateContact(_details.PlayerSeat, seat);
        bool promisedDate = manualPromisedDate || incoming is { Action: (int)CampusAction.PromisedDate };
        var greetingContext = ordinaryGreeting && !manualPromisedDate ? _autonomy!.BeginManualGreetingContact(seat) : null;
        if (manualPromisedDate)
        {
            _autonomy!.BeginManualPromisedDateContact(seat);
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
                _population.Move(seat, _currentRoom, partnerPose);
            }
        }

        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        var social = ClassSaves.Instance.Social;
        int roomOccupants = _autonomy!.RoomOccupants(_currentRoom);

        bool CanMeetInRoom(int room)
        {
            var route = _room.GetRoute(_currentRoom, room);

            return route.Count > 0;
        }

        void RequestCue(CampusCue cue)
        {
            CueRequested?.Invoke(cue);
        }

        _conversation = new CampusConversation
        {
            Name = "Conversation",
            Room = _currentRoom,
            Period = _period,
            RoomOccupants = roomOccupants,
            CanMeetInRoom = CanMeetInRoom,
            FightWon = fightWon,
            InitialReply = initialReply,
            HomeContinuation = homeContinuation,
            EncounterEndingResult = encounterEndingResult,
            IsPromisedDate = promisedDate,
            DateInitiatorSeat = promisedDate ? dateInitiatorSeat ?? (manualPromisedDate ? _details.PlayerSeat : seat) : null,
            DateReturnOutcome = dateReturnOutcome,
            GreetingContext = greetingContext,
        };
        _conversation.Configure(_details, social, seat);
        if (publicSlap)
        {
            _conversation.ConfigurePublicSlap();
        }
        else if (!promisedDate && incoming is { } proposal)
        {
            _conversation.ConfigureIncoming(proposal.Action, seat, proposal.AboutSeat);
        }
        else if (interruptedPartner is { } other)
        {
            var interruptedEncounter = _autonomy.BeginPlayerEncounterInterruption(seat, other);
            _conversation.ConfigureInterruption(other, interruptedEncounter);
        }

        _conversation.ThreeCharacterEncounterStarted += BeginThreeCharacterEncounter;
        _conversation.Closed += CloseConversation;
        _conversation.ActionResolved += ApplyConversationCost;
        _conversation.ReplyStarted += StartPairedGesture;
        _conversation.CueRequested += RequestCue;
        _conversation.GreetingStartledConsumed += () => _autonomy!.ConsumeGreetingStartled(seat);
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
        _conversation = null;
        if (conversation.InterruptedEncounter is { } cancelledEncounter && conversation.EncounterResult is null)
        {
            _autonomy?.CancelPlayerEncounterInterruption(cancelledEncounter);
        }

        if (conversation.ResolvedInterruptionPartner is { } other)
        {
            _autonomy?.CompleteInterruption(conversation.PartnerSeat, other);
        }

        if (conversation.CompletedDate)
        {
            _autonomy?.CompletePromisedDateReturn(conversation.PartnerSeat);
        }
        else if (!conversation.DepartingDate && !CloseManualIntervention(conversation) && !ClosePublicSlap(conversation) && !CloseManualFight(conversation))
        {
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
            var social = ClassSaves.Instance.Social;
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

        if (conversation.Outcome is { } terminal && ClassSaves.Instance.Social.GetEncounterRequest(terminal, _currentRoom) is { } terminalEncounter)
        {
            CampusEncounterRequest[] requests = [terminalEncounter];
            RequestEncounters(requests);
        }
        else if (conversation.Outcome is { Response: (int)CampusResponse.Accepted } result)
        {
            {
                switch (result.Action)
                {
                    case (int)CampusAction.RecruitToClub:
                        int club = _details.Roster[result.InitiatorSeat].Club;
                        ChangeClub(result.RecipientSeat, club);
                        break;
                    case (int)CampusAction.Fight:
                        StartFight(result);
                        break;
                    case >= (int)CampusAction.Caress and <= (int)CampusAction.Touch:
                    case (int)CampusAction.RequestKiss:
                    case (int)CampusAction.RequestHug:
                        break;
                    default:
                        if (!HandleIncomingReaction(result) && _autonomy?.ExecutePlayerOrder(result) != true)
                        {
                            StartPlayerActivity(result);
                        }
                        break;
                }
            }
        }
        RefreshSimulationReservations();
        RefreshHud();
    }

    private void ChangeClub(int seat, int club)
    {
        var member = _details.Roster[seat] with
        {
            Club = club
        };
        if (ClassSaves.Instance.SetMember(seat, member))
        {
            _details.Roster[seat] = member;
        }
    }

    private void StartPlayerActivity(CampusSocialOutcome outcome)
    {
        if (_autonomy is not { } autonomy)
        {
            return;
        }

        int partner = outcome.InitiatorSeat == _details.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        int destination = outcome.Action switch
        {
            (int)CampusAction.SkipClass => (int)CampusRoom.Rooftop,
            (int)CampusAction.SkipClassWithEncounter or (int)CampusAction.SkipClassSurpriseEncounter => (int)CampusRoom.Infirmary,
            _ => autonomy.PairDestination(outcome.Action, outcome.InitiatorSeat, _currentRoom),
        };
        if (destination < 0 || !autonomy.CanStartPlayerActivity(partner) ||
            (destination != _currentRoom && !QueueRoomRoute(destination)))
        {
            return;
        }

        _playerActivity = true;
        if (outcome.Action is (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)
        {
            _homeActivityOutcome = outcome;
        }
        else if (outcome.Action is >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter)
        {
            _skipClassOutcome = outcome;
        }
        autonomy.StartPlayerActivity(outcome, destination);
    }

    private void FinishPlayerActivity(
        int action,
        int initiator,
        IReadOnlyList<int> participants,
        bool success,
        int? result)
    {
        ClearPlayerGroupLine();
        if (success && action is >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter)
        {
            BeginSkipClassActivity(_skipClassOutcome!);
            _skipClassOutcome = null;

            return;
        }
        if (initiator == _details.PlayerSeat && action is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke or (int)CampusAction.GroupEncounter)
        {
            ClearPlayerGroupCall();
        }

        if (success && action is (>= (int)CampusAction.GoHome and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward or >= (int)CampusAction.GroupHaveFun and <= (int)CampusAction.GroupGoToKaraoke) && _currentRoom == (int)CampusRoom.Station)
        {
            int exit = action switch
            {
                (int)CampusAction.HaveFun or (int)CampusAction.GroupHaveFun => FunOutingExitRoom,
                (int)CampusAction.GoEat or (int)CampusAction.GroupGoEat => MealOutingExitRoom,
                (int)CampusAction.GoToKaraoke or (int)CampusAction.GroupGoToKaraoke => (int)CampusRoom.Karaoke,
                _ => (int)CampusRoom.MaleHome + _details.Roster[initiator].Gender
            };
            const int variant = 0;
            var path = _room.PathToStationExit(_actor.Position, exit, variant);
            if (path.Count != 0)
            {
                foreach (int companion in participants.Prepend(initiator).Where(
                    seat => seat != _details.PlayerSeat))
                {
                    _autonomy?.WalkCompanionToStationExit(companion, exit, variant);
                }

                _stationDeparture = new(action, initiator, participants);
                SetWaypoints(path);

                return;
            }
        }
        if (success && result is { } score && ShowActivityResult(action, initiator, score))
        {
            return;
        }

        if (_activityPresentation is not null)
        {
            RevealActivity();

            return;
        }
        _playerActivity = false;
        RefreshHud();
    }

    private void StartPlayerGroup(int action)
    {
        if (!CanNavigate || InDoorway)
        {
            return;
        }

        if (action == (int)CampusAction.GroupBefriend)
        {
            if (_details.Roster.Count >= MinimumBefriendGroupSize)
            {
                OpenGroupSubject();
            }

            return;
        }
        StartPlayerGroup(action, null);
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

    private void StartPlayerGroup(int action, int? subject)
    {
        if (!CanNavigate || InDoorway || _autonomy is not { } autonomy)
        {
            return;
        }

        if (autonomy.PreparePlayerGroup(
            action,
            _currentRoom,
            _period,
            subject) is not { } group)
        {
            _hud.ShowNotice("No one agreed to join.");

            return;
        }
        StopWalking();
        CueRequested?.Invoke(CampusCue.Confirm);
        _playerActivity = true;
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
            _hud.ShowNotice("This encounter scene is unavailable.");
        }
    }

    internal void ShowEncounterNotice(string message)
    {
        _hud.ShowNotice(message);
    }

    internal Control EncounterBackdrop(CampusEncounterRequest request)
    {
        global::CampusRoomView receiverRoom = _room;
        int computedId = request.Room;
        bool computedEvening = _period == CampusPeriod.Evening;

        return receiverRoom.CreateEncounterBackdrop(
            computedId,
            computedEvening,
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
        var start = _actor.Position;
        int destination = _route.Peek();
        var path = _room.PathToDoor(start, destination);
        _crossing = path.ExitFrame;
        if (path.Points.Count == 0 || _crossing is null)
        {
            StopWalking();
            _autonomy?.CancelPlayerActivity();
            _hud.ShowNotice("There is no walkable route to that doorway.");

            return false;
        }
        _hud.ShowNotice("");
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
        FinishDismissal();
        CancelSpecialDoor();
        _clothesArrival = null;
        _route.Clear();
        _waypoints.Clear();
        _crossing = null;
        _statueArrival = null;
        _pursuitSeat = null;
        _queuedSeat = null;
        _approachingClassmate = false;
        _arriving = false;
        _hud.SetTarget("");
        _avatar?.SetWalking(false);
    }

    private void FollowRoute(float distance)
    {
        _room.UpdatePath(_currentRoom, _actor.Position, _waypoints);
        while (_waypoints.TryPeek(out var target))
        {
            var offset = target - _actor.Position;
            float length = new Vector2(offset.X, offset.Z).Length();
            if (length > RouteDirectionTolerance)
            {
                var actor = _actor;
                float yaw = Mathf.Atan2(offset.X, offset.Z);
                actor.Rotation = new Vector3(0, yaw, 0);
            }

            if (distance < length)
            {
                var currentPosition = _actor.Position;
                float routeWeight = distance / length;
                var next = currentPosition.Lerp(target, routeWeight);
                if (_room.TryFloorHeight(next, out float height))
                {
                    next.Y = height;
                }

                _actor.Position = next;

                return;
            }
            _actor.Position = target;
            distance -= length;
            _waypoints.Dequeue();
        }

        bool arrived = _arriving;
        _arriving = false;
        if (_clothesArrival is { } clothes)
        {
            OpenClothesSelector(clothes);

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
            _avatar?.SetWalking(false);
            if (departure.Action == (int)CampusAction.GoHome)
            {
                _playerActivity = false;
                Advance(false);
            }
            else
            {
                BeginOuting(departure);
            }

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
                _hud.ShowNotice("The original room artwork could not be loaded.");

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
        if (_queuedSeat is { } queued)
        {
            StartPursuit(queued);
        }
        else if (_pursuitSeat is { } seat && _population.TryGetLocation(seat, out var target))
        {
            if (target.Room != _currentRoom)
            {
                if (_route.Count > 0 && _route.Last() == target.Room)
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
                FinishApproach(target.Pose.Origin);
            }
            else
            {
                _route.Clear();
                ApproachClassmate(target.Pose.Origin);
            }
        }
        else if (_route.Count > 0)
        {
            StartNextLeg();
        }
        else if (arrived)
        {
            global::System.Collections.Generic.IReadOnlyList<global::Godot.Vector3> computedPoints = _room.PathIntoView(_actor.Position);
            SetWaypoints(computedPoints);
        }
        else
        {
            _avatar?.SetWalking(false);
        }
    }

    private bool ShowRoom(int room, bool? evening = null, string? crossing = null)
    {
        var roomView = _room;
        bool showEvening = evening ?? _period == CampusPeriod.Evening;
        if (!roomView.ShowRoom(room, showEvening, crossing))
        {
            return false;
        }

        if (room != _currentRoom)
        {
            StopNpcVoice();
        }

        var transform = crossing is null && room == _currentRoom && _actor.GetParent() is not null
            ? _actor.Transform : _room.SpawnTransform;
        _actor.GetParent()?.RemoveChild(_actor);
        _actor.Transform = transform;
        _room.ActorRoot!.AddChild(_actor);
        _currentRoom = room;
        _avatar?.SetRoomFootwear(room);
        if (_population.SchoolDay is { } schoolDay)
        {
            schoolDay.EnterRoom(_details.PlayerSeat, room);
            RefreshPlayerAppearance();
            if (_avatar is { } avatar)
            {
                bool carryingBag = schoolDay.CarryingBag(_details.PlayerSeat);
                avatar.SetCarryingBag(carryingBag);
            }
        }
        SetMeta("room_id", room);
        _room.RefreshClothesControl();
        if (_dismissalDestination == room)
        {
            // GetOut completes on room entry, before the arrival path finishes (5A8670).
            FinishDismissal();
        }
        else if (_dismissalDestination is not null)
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
        int seat,
        int room,
        AudioStream stream,
        bool background)
    {
        var settings = GameSettings.Instance;
        if (room != _currentRoom || background && !settings.GetValue("additional", "background_voices_enabled").AsBool() ||
            !_details.Roster.TryGetValue(seat, out var speaker))
        {
            return;
        }

        // 4E1610 uses full voice gain; Listen applies to overheard conversations.
        float gain = background ? settings.GetValue("additional", "background_voice_volume").AsSingle() / VolumePercentScale : 1;
        if ((uint)speaker.Personality < GameSettings.Personalities.Length)
        {
            string key = GameSettings.Personalities[speaker.Personality].ToLowerInvariant();
            string enabledKey = key + "_enabled";
            if (!settings.GetValue("sound", enabledKey).AsBool())
            {
                return;
            }

            string volumeKey = key + "_volume";
            gain *= settings.GetValue("sound", volumeKey).AsSingle() / VolumePercentScale;
        }
        float volume = settings.ChannelVolumeDb("voice", gain);
        if (volume <= MutedVolumeDb)
        {
            return;
        }

        if (!_npcVoices.TryGetValue(seat, out var voice))
        {
            voice = new AudioStreamPlayer
            {
                Name = $"NpcVoice{seat:D2}"
            };
            _npcVoices.Add(seat, voice);
            AddChild(voice);
        }
        voice.VolumeDb = volume;
        voice.Stream = stream;
        voice.Play();
    }

    private void StopNpcLine(int seat)
    {
        if (_npcVoices.TryGetValue(seat, out var voice))
        {
            voice.Stop();
        }
    }

    private void StopNpcVoice()
    {
        foreach (var voice in _npcVoices.Values)
        {
            voice.Stop();
        }
    }

    private void Advance(bool manual)
    {
        if (_periodTransition is not null || _goingHome || _map.Visible || _conversation is not null || _groupSubject is not null || _playerActivity ||
            (manual && !CampusSchedule.IsFreeTime(_period)))
        {
            return;
        }
        // 564290 case 3 plays UI slot12 before requesting the period change.
        if (manual)
        {
            CueRequested?.Invoke(CampusCue.Open);
        }

        // 566490 requests expiry; 447E50 holds the transition until GetOut finishes.
        if (_dismissalDestination is not null)
        {
            _dismissalAdvanceRequested |= manual;

            return;
        }

        bool manualAdvance = manual || _dismissalAdvanceRequested;
        _dismissalAdvanceRequested = false;
        BeginPeriodTransition(manualAdvance);
    }

    private void AdvancePeriodCore(bool manual)
    {
        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        var next = NextRequestedPeriod();
        if (!_periodAssetsPrepared)
        {
            PreparePeriodState(next);
        }

        if (next == CampusPeriod.Home)
        {
            _goingHome = true;
            RefreshHud();
            HomeRequested?.Invoke();

            return;
        }

        _hud.ShowNotice("");
        if (!_periodAssetsPrepared)
        {
            ApplyPeriodRoom(next);
        }

        _period = next;
        _skipClassNextPeriod = null;
        ResetPeriodClock();
        RefreshHud();
    }

    private void PreparePeriodState(CampusPeriod next)
    {
        int[] loadedSeats = _details.Roster.Keys.ToArray();
        ClassSaves.Instance.Social.SettlePeriod(next, _details.Weekday, loadedSeats);
        _periodNewcomerSeat = next is CampusPeriod.BeforeClass or CampusPeriod.Home
            ? -1 : ClassSaves.Instance.Social.SelectNewcomer(CampusSocialState.Draw);
        _autonomy?.Reset();
    }

    private void ApplyPeriodRoom(CampusPeriod next)
    {
        _population.SetPeriod(next);
        if (_avatar is { } avatar)
        {
            bool carryingBag = _population.SchoolDay.CarryingBag(_details.PlayerSeat);
            avatar.SetCarryingBag(carryingBag);
        }
        if (_details.Weekday == DayOfWeek.Sunday && next == CampusPeriod.Evening)
        {
            // 55DAA0 resets Sunday attendance at period8. Date returnees
            // bypass that lottery; the manual player always returns to station.
            if (!ShowRoom((int)CampusRoom.Station, evening: true))
            {
                _hud.ShowNotice("The original station could not be loaded.");

                return;
            }
            if (_population.HasSundayDateReturn)
            {
                var station = _room;
                int home = (int)CampusRoom.MaleHome + _player.Gender;
                if (station.TryStationAnchor(home, 0, out var stationPose))
                {
                    _actor.Transform = stationPose;
                }
            }

            _population.BeginSundayEvening(
                ClassSaves.Instance.Social,
                CampusSocialState.Draw,
                _currentRoom,
                _actor.Position);
            _autonomy?.InitializeLunchWithdrawal(next);
            ShowClassmates();
            RefreshAutoPlayerPopulationPose();

            return;
        }
        if (CampusSchedule.ActivityRoom(next, _details, _player) is { } activityRoom && activityRoom != _currentRoom)
        {
            if (!ShowRoom(activityRoom))
            {
                _hud.ShowNotice("The original activity room could not be loaded.");
            }
        }
        else if (next == CampusPeriod.Evening)
        {
            ShowRoom(_currentRoom, true);
        }

        _population.ApplyPeriod(next, _currentRoom, _actor.Position);
        if (_skipClassPlayerPosition is { } preserved)
        {
            _actor.Position = preserved;
            _skipClassPlayerPosition = null;
        }
        _autonomy?.InitializeLunchWithdrawal(next);
        ShowClassmates();
        RefreshAutoPlayerPopulationPose();
    }

    private void RefreshHud()
    {
        global::Godot.StringName computedName2 = "period";
        global::Godot.Variant computedPeriod = (int)_period;
        SetMeta(computedName2, computedPeriod);
        global::CampusHud receiverHud2 = _hud;
        global::CampusPeriod computedPeriod2 = _period;
        bool computedInteractive = CanNavigate && !_map.Visible;
        bool? computedCanAdvance = CanUseCampusControls && !_map.Visible;
        bool dismissed = _dismissalDestination is not null;
        bool showHotspots = !dismissed;
        receiverHud2.Refresh(
            computedPeriod2,
            computedInteractive,
            computedCanAdvance,
            dismissed);
        _room.SetHotspotsVisible(showHotspots);
        _room.RefreshClothesControl();
    }
}
