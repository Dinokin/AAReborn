using Godot;

internal enum CampusCue
{
    Open, Confirm, Back
}

public partial class CampusScreen : Control
{
    private const int Station = 39;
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
    private int _currentRoom = Station;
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
    internal bool RoomAvailable
    {
        get; private set;
    }

    internal void Configure(ClassData details, RosterMember player)
    {
        _details = details;
        _player = player;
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

        RoomAvailable = ShowRoom(Station);
        if (RoomAvailable)
        {
            _population.Configure(
                _details,
                _room,
                _currentRoom,
                _actor.Position);
            if (_details.Weekday != DayOfWeek.Sunday)
            {
                _population.BeginMorning(
                    ClassSaves.Instance.Social,
                    CampusSocialState.Draw,
                    _currentRoom,
                    _actor.Position);
            }
            else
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
                0,
                () => (_currentRoom, _actor.Transform),
                room => _currentRoom == room && _route.Count == 0 && _waypoints.Count == 0,
                CampusSocialState.Draw);
            _autonomy.ManualPlayerMotion = () => _avatar?.ControllerMotion ?? (false, false, 1f);
            _autonomy.SpeechStarted += PlayNpcLine;
            _autonomy.SpecialNoticeRemovalRequested += QueueSpecialRemoval;
            _autonomy.PlayerEffortRequested += StartEffortPrompt;
            _autonomy.PlayerActivityFinished += FinishPlayerActivity;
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
                _avatar.SetRoomFootwear(Station);
                _avatar.SetCarryingBag(_population.SchoolDay.CarryingBag(_details.PlayerSeat));
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
            {
                GD.PushWarning($"Could not load the campus player model. {error.Message}");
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

    internal void SelectRosterTarget(int seat)
    {
        if (!CanNavigate || !_population.TryGetLocation(seat, out _))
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
        if (HandleScheduledInput(input))
        {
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

        if (ProcessActivityPresentation(delta) || ProcessIncomingGroup(delta) || ProcessEffortPrompt(delta) || ProcessPairedGesture(delta) || ProcessFight(delta) || ProcessOuting(delta) ||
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
                FollowRoute((float)delta * CampusMotion.MovementSpeed(_player, running: true, playerRate));
            }
        }
        if (_conversation is not null)
        {
            return;
        }

        UpdateClassmateRing();

        if (periodExpired)
        {
            Advance(false);
        }
    }

    private bool CanNavigate
    {
        get
        {
            return !AutoPlayer && CanUseCampusControls;
        }
    }

    private bool CanUseCampusControls
    {
        get
        {
            return _periodTransition is null && !HasActiveEncounter && RoomAvailable && CampusSchedule.IsFreeTime(_period) && !_goingHome &&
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
        if (!CanNavigate || InDoorway || (_pursuitSeat ?? ClassmateAt(_room.GetLocalMousePosition())) is not { } seat ||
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

        if (_room.GetRoute(_currentRoom, destination).Count < 2)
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
        if (path.Count < 2)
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

        if (target.Room != _currentRoom && _room.GetRoute(_currentRoom, target.Room).Count < 2)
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
        _pursuitRefresh = 0.25;
        ShowTarget(seat);
        if (target.Room == _currentRoom)
        {
            ApproachClassmate(target.Pose.Origin);
        }
    }

    private void ShowTarget(int seat)
    {
        var member = _details.Roster[seat];
        _hud.SetTarget($"{member.Family} {member.Given}");
    }

    private void ApproachClassmate(Vector3 target)
    {
        var path = _room.PathToClassmate(_actor.Position, target);
        if (path.Count == 0)
        {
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
        float distance = HorizontalDistance(previous, path[^1]);
        if (distance > ClassmateClearance)
        {
            _waypoints.Enqueue(previous.Lerp(path[^1], 1 - ClassmateClearance / distance));
        }

        _approachingClassmate = true;
        _approachGoal = target;
        _avatar?.SetRunning(_waypoints.Count > 0);
        if (_waypoints.Count == 0)
        {
            FinishApproach(target);
        }
    }

    private void RefreshPursuit(double delta)
    {
        // Finish the selected doorway leg before routing toward a moving classmate again.
        if (_pursuitSeat is not { } seat || _arriving || _crossing is not null ||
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

        _pursuitRefresh = 0.25;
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
        if (seat.HasValue && HorizontalDistance(_actor.Position, target) > ClassmateClearance + 0.01f)
        {
            ApproachClassmate(target);

            return;
        }
        var facing = target - _actor.Position;
        if (facing.X != 0 || facing.Z != 0)
        {
            _actor.Rotation = new Vector3(0, Mathf.Atan2(facing.X, facing.Z), 0);
        }

        _pursuitSeat = null;
        _approachingClassmate = false;
        _avatar?.SetWalking(false);
        if (seat is { } partner)
        {
            OpenConversation(partner);
        }
    }

    private static float HorizontalDistance(Vector3 start, Vector3 end)
    {
        return new Vector2(end.X - start.X, end.Z - start.Z).Length();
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
        return new Rect2(Vector2.Zero, _room.Size).HasPoint(position) && _room.TryPointerRay(position, out var origin, out var ray)
            ? _population.PickVisibleClassmate(origin, ray, _avatar?.PickDistance(origin, ray) ?? float.PositiveInfinity)
            : null;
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
        bool publicSlap = false)
    {
        if (!CanNavigate || !_population.TryGetLocation(seat, out var partner) ||
            partner.Room != _currentRoom && initialReply is null)
        {
            return false;
        }

        int? interruptedPartner = null;
        if (incoming is null && fightWon is null && initialReply is null && _autonomy?.CanStartPlayerConversation(seat) == false)
        {
            interruptedPartner = _autonomy.InterruptiblePartner(seat, _currentRoom);
            if (interruptedPartner is null)
            {
                _hud.ShowNotice("That classmate is busy.");

                return false;
            }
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
        bool ordinaryGreeting = !publicSlap && interruptedPartner is null && incoming is null && fightWon is null;
        bool sundayMorningGreeting = ordinaryGreeting && _period == CampusPeriod.BeforeClass &&
            _details.Weekday == DayOfWeek.Sunday;
        bool promisedDate = sundayMorningGreeting && social.HasDatePromise(_details.PlayerSeat, seat);
        int roomOccupants = _autonomy!.RoomOccupants(_currentRoom);

        bool CanMeetInRoom(int room)
        {
            var route = _room.GetRoute(_currentRoom, room);

            return route.Count > 0;
        }

        void DateReturned()
        {
            ShowDateReturn(seat);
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
            IsPromisedDate = promisedDate,
        };
        _conversation.Configure(_details, social, seat);
        if (publicSlap)
        {
            _conversation.ConfigurePublicSlap();
        }
        else if (incoming is { } proposal)
        {
            _conversation.ConfigureIncoming(proposal.Action, seat, proposal.AboutSeat);
        }
        else if (interruptedPartner is { } other)
        {
            _conversation.ConfigureInterruption(other);
        }

        _conversation.Closed += CloseConversation;
        _conversation.ActionResolved += ApplyConversationCost;
        _conversation.DateReturned += DateReturned;
        _conversation.CueRequested += RequestCue;
        _hud.Hide();
        PauseRoomActors(true);
        AddChild(_conversation);
        _conversation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        RefreshSimulationReservations();

        return true;
    }

    private void CloseConversation()
    {
        if (_conversation is not { } conversation)
        {
            return;
        }

        _conversation = null;
        if (conversation.ResolvedInterruptionPartner is { } other)
        {
            _autonomy?.CompleteInterruption(conversation.PartnerSeat, other);
        }

        if (!CloseManualIntervention(conversation) && !ClosePublicSlap(conversation))
        {
            _autonomy?.ReleasePlayerPrompt(conversation.PartnerSeat);
        }

        RemoveChild(conversation);
        conversation.QueueFree();
        PauseRoomActors(false);
        RefreshSimulationReservations();
        _hud.SetTarget("");
        _hud.Show();
        if (conversation.CompletedDate)
        {
            if (_currentRoom != Station)
            {
                ShowDateReturn(conversation.PartnerSeat);
            }

            Advance(false);

            return;
        }

        if (conversation.Outcome is { Response: 1 } result)
        {
            if (ClassSaves.Instance.Social.GetEncounterRequest(result, _currentRoom) is { } encounter)
            {
                RequestEncounters([encounter]);
            }
            else if (result.Action == 39)
            {
                int club = _details.Roster[result.InitiatorSeat].Club;
                ChangeClub(result.RecipientSeat, club);
            }
            else if (result.Action == 34)
            {
                StartFight(result);
            }
            else if (result.Action is >= 44 and <= 47)
            {
                StartPairedGesture(result);
            }
            else if (!HandleIncomingReaction(result) && _autonomy?.ExecutePlayerOrder(result) != true)
            {
                StartPlayerActivity(result);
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
        int destination = autonomy.PairDestination(outcome.Action, outcome.InitiatorSeat, _currentRoom);
        if (destination < 0 || !autonomy.CanStartPlayerActivity(partner) ||
            (destination != _currentRoom && !QueueRoomRoute(destination)))
        {
            return;
        }

        _playerActivity = true;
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
        if (initiator == _details.PlayerSeat && action is >= 53 and <= 60)
        {
            ClearPlayerGroupCall();
        }

        if (success && action is (>= 27 and <= 31 or >= 58 and <= 60) && _currentRoom == Station)
        {
            int exit = action switch
            {
                28 or 58 => 41,
                29 or 59 => 42,
                30 or 60 => 40,
                _ => 43 + _details.Roster[initiator].Gender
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

        if (action == 61)
        {
            if (_details.Roster.Count >= 3)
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
            StartPlayerGroup(61, seat);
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
        return _room.CreateEncounterBackdrop(
            request.Room,
            _period == CampusPeriod.Evening,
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

        var points = _room.PathToStatue(_actor.Position, out var pose);
        if (points.Count == 0)
        {
            return;
        }

        _autonomy?.TakeManualPlayerControl();
        StopWalking();
        _statueArrival = pose;
        SetWaypoints(points);
    }

    private bool StartNextLeg()
    {
        var points = _room.PathToDoor(_actor.Position, _route.Peek(), out _crossing);
        if (points.Count == 0 || _crossing is null)
        {
            StopWalking();
            _autonomy?.CancelPlayerActivity();
            _hud.ShowNotice("There is no walkable route to that doorway.");

            return false;
        }
        _hud.ShowNotice("");
        SetWaypoints(points);

        return true;
    }

    private void SetWaypoints(IReadOnlyList<Vector3> points)
    {
        foreach (var point in points)
        {
            _waypoints.Enqueue(point);
        }

        _avatar?.SetRunning(points.Count > 0);
    }

    private void StopWalking()
    {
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
        while (_waypoints.TryPeek(out var target))
        {
            var offset = target - _actor.Position;
            float length = new Vector2(offset.X, offset.Z).Length();
            if (length > 0.001f)
            {
                _actor.Rotation = new Vector3(0, Mathf.Atan2(offset.X, offset.Z), 0);
            }

            if (distance < length)
            {
                var next = _actor.Position.Lerp(target, distance / length);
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
            if (departure.Action == 27)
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
            _actor.Rotation = new Vector3(0, Mathf.Atan2(statue.Basis.Z.X, statue.Basis.Z.Z), 0);
            _avatar?.SetWalking(false);
            StopNpcVoice();
            StatueRequested?.Invoke();

            return;
        }
        if (_crossing is { } exit)
        {
            _crossing = null;
            if (!ShowRoom(_route.Dequeue(), crossing: exit))
            {
                StopWalking();
                _autonomy?.CancelPlayerActivity();
                _hud.ShowNotice("The original room artwork could not be loaded.");

                return;
            }
            ShowClassmates();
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
            SetWaypoints(_room.PathIntoView(_actor.Position));
        }
        else
        {
            _avatar?.SetWalking(false);
        }
    }

    private bool ShowRoom(int room, bool? evening = null, string? crossing = null)
    {
        if (!_room.ShowRoom(room, evening ?? _period == CampusPeriod.Evening, crossing))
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
            _avatar?.SetCarryingBag(schoolDay.CarryingBag(_details.PlayerSeat));
        }
        SetMeta("room_id", room);
        _room.RefreshClothesControl();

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

    private void PlayNpcLine(int seat, int room, AudioStream stream)
    {
        var settings = GameSettings.Instance;
        if (room != _currentRoom || !settings.GetValue("additional", "background_voices_enabled").AsBool() ||
            !_details.Roster.TryGetValue(seat, out var speaker))
        {
            return;
        }

        float gain = settings.GetValue("additional", "background_voice_volume").AsSingle() / 100f;
        if ((uint)speaker.Personality < GameSettings.Personalities.Length)
        {
            string key = GameSettings.Personalities[speaker.Personality].ToLowerInvariant();
            if (!settings.GetValue("sound", key + "_enabled").AsBool())
            {
                return;
            }

            gain *= settings.GetValue("sound", key + "_volume").AsSingle() / 100f;
        }
        float volume = settings.ChannelVolumeDb("voice", gain);
        if (volume <= -100)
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

        BeginPeriodTransition(manual);
    }

    private void AdvancePeriodCore(bool manual)
    {
        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        var next = CampusSchedule.Next(_period, _details.Weekday, _details.CycleDay);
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
        ResetPeriodClock();
        RefreshHud();
    }

    private void PreparePeriodState(CampusPeriod next)
    {
        int[] loadedSeats = _details.Roster.Keys.ToArray();
        ClassSaves.Instance.Social.SettlePeriod(next, _details.Weekday, loadedSeats);
        _autonomy?.Reset();
    }

    private void ApplyPeriodRoom(CampusPeriod next)
    {
        _population.SetPeriod(next);
        _avatar?.SetCarryingBag(_population.SchoolDay.CarryingBag(_details.PlayerSeat));
        if (_details.Weekday == DayOfWeek.Sunday && next == CampusPeriod.Evening)
        {
            // 55DAA0 resets Sunday attendance at period8. Date returnees
            // bypass that lottery; the manual player always returns to station.
            if (!ShowRoom(Station, evening: true))
            {
                _hud.ShowNotice("The original station could not be loaded.");

                return;
            }
            if (_population.HasSundayDateReturn && _room.TryStationAnchor(43 + _player.Gender, 0, out var stationPose))
            {
                _actor.Transform = stationPose;
            }

            _population.BeginSundayEvening(
                ClassSaves.Instance.Social,
                CampusSocialState.Draw,
                _currentRoom,
                _actor.Position);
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
        ShowClassmates();
        RefreshAutoPlayerPopulationPose();
    }

    private void RefreshHud()
    {
        SetMeta("period", (int)_period);
        _hud.Refresh(_period, CanNavigate && !_map.Visible, CanUseCampusControls && !_map.Visible);
        _room.RefreshClothesControl();
    }
}
