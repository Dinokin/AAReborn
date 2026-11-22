internal sealed partial class CampusAutonomy
{
    private readonly NpcPlanner _planner;
    private readonly Dictionary<int, double> _ready = [];
    private readonly Func<int>? _sharedDraw;

    internal void Update(
        double delta,
        CampusPeriod period,
        float movementScale,
        int playerRoom)
    {
        bool autoPlayerEnabled = CampusSocialRules.AdditionalFlag("pc_auto_mode");
        SyncAutoPlayer(autoPlayerEnabled);
        var schoolDay = _actors.SchoolDay;
        if (schoolDay.Period != period)
        {
            _actors.SetPeriod(period);
        }
        InitializeLunchWithdrawal(period);
        // 55BA10 latches classroom entry until the daily reset in 519FD0.
        foreach (int actorSeat in _class.Roster.Keys)
        {
            if (TryTargetLocation(actorSeat, out var location) && location.Room == (int)CampusRoom.Classroom)
                schoolDay.RecordClassroomVisit(actorSeat);
        }

        if (!CampusSchedule.IsFreeTime(period) || delta <= 0)
        {
            return;
        }

        _period = period;
        _movementScale = movementScale;
        _clock += delta;
        _publicContactFrameMilliseconds = delta * CampusMillisecondsPerSecond;
        ApplyAauRoutineChanges();
        UpdateActionMotion(delta);

        int player = _class.PlayerSeat;
        // 55BA10 shuffles the full roster on every active update, including the manual
        // player's slot, before eligibility checks. Individual timers gate new plans.
        var order = _class.Roster.Keys.ToArray();
        for (int shuffleIndex = 1; shuffleIndex < order.Length; shuffleIndex++)
        {
            int swap = Draw() % (shuffleIndex + 1);
            (order[shuffleIndex], order[swap]) = (order[swap], order[shuffleIndex]);
        }
        foreach (int actorSeat in order)
        {
            if (_lunchWithdrawn.Contains(actorSeat))
            {
                continue;
            }

            if (UpdatePublicContactSeat(actorSeat))
            {
                continue;
            }

            if (_routines.TryGetValue(actorSeat, out var routine) && !IsManualRoutineHeld(routine) &&
                !IsPairedControllerRoutine(routine))
            {
                UpdateRoutine(routine, 0);
            }
            if (IsManualInteractionReserved(actorSeat))
            {
                continue;
            }

            if (IsManualPlayer(actorSeat))
            {
                continue;
            }
            // A preceding handler can end a pair or cross a doorway. Later
            // actors must see those new reservations and current room IDs.
            var busy = ReservedSeats();
            if (!_actors.TryGetLocation(actorSeat, out var location) || location.Room is >= PublicActivityRoomLimit and <= LastFollowerTimeoutPausedRoom)
            {
                continue;
            }
            // An unoccupied wanderer can notice a pair without first finishing
            // its walk (553220 excludes paired state 7, not locomotion).
            bool unpairedWander = _routines.TryGetValue(actorSeat, out var wanderingRoutine) && !wanderingRoutine.AutomaticPartingDeparture && !wanderingRoutine.PublicReactionEscape && wanderingRoutine.Plan.Action == (int)CampusAction.None &&
                !wanderingRoutine.Plan.TargetSeat.HasValue &&
                wanderingRoutine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local or RoutineStage.Acting;
            bool unpairedLink = _routines.TryGetValue(actorSeat, out var observationLink) && OrdinaryLinkCanReact(observationLink);
            if ((!busy.Contains(actorSeat) || unpairedWander || unpairedLink) &&
                (PlanEncounterContinuation(actorSeat, busy) || PlanEncounterObservation(actorSeat, busy)))
            {
                continue;
            }

            if (_routines.TryGetValue(actorSeat, out var planningLink) && planningLink.Plan.Action == StalkFromAfarAction &&
                planningLink.OrdinaryLink is { } planningState)
            {
                planningState.ControllerTarget = null; //517C80 clears158 before priority/ordinary planning.
            }

            var idleReaction = SelectIdleObservationReaction(actorSeat, location.Room, busy);
            if (idleReaction.HasValue)
                _publicReactionPromptOpened = false;
            var previousRoutine = _routines.GetValueOrDefault(actorSeat);
            bool reacted = idleReaction is { } idleToken
                ? DispatchIdleObservationReaction(actorSeat, location.Room, idleToken, busy)
                : TryPlanPublicReaction(actorSeat, delta, busy);
            if (reacted)
            {
                PublishAauReactionIntent(actorSeat, previousRoutine);
                InitializePendingOrdinaryLink(actorSeat);
                if (_publicReactionPromptOpened)
                {
                    break;
                }

                continue;
            }
            bool linkedOrdinary = _routines.TryGetValue(actorSeat, out var linked) && OrdinaryLinkCanPlan(linked);
            if (UpdateIdleGreetingPose(actorSeat))
            {
                InitializePendingOrdinaryLink(actorSeat);

                continue;
            }
            if (busy.Contains(actorSeat) && !linkedOrdinary || _clock < _ready.GetValueOrDefault(actorSeat))
            {
                InitializePendingOrdinaryLink(actorSeat);
                continue;
            }
            var subjects = new List<NpcCandidate>();
            foreach (int candidate in _actors.Seats)
            {
                if (!IsManualPlayer(candidate) && _actors.TryGetLocation(candidate, out var candidateLocation))
                {
                    var subject = new NpcCandidate(candidate, candidateLocation.Room);
                    subjects.Add(subject);
                }
            }
            if (IsManualPlayer(player) && playerRoom is >= 0 and < PublicActivityRoomLimit && _class.Roster.ContainsKey(player))
            {
                var playerSubject = new NpcCandidate(player, playerRoom);
                subjects.Add(playerSubject);
            }
            if (Plan(
                actorSeat,
                location.Room,
                period,
                subjects,
                busy))
            {
                break;
            }
            InitializePendingOrdinaryLink(actorSeat);
        }
        _social.UpdatePopularityCache();
    }

    private bool Plan(
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        List<NpcCandidate> subjects,
        HashSet<int> busy)
    {
        var candidates = subjects.Where(
            candidate => candidate.Seat != actorSeat &&
            (!IsManualPlayer(candidate.Seat) || PlayerPrompt is not null) &&
            IsAvailableOrdinaryTarget(candidate.Seat, busy)).ToList();
        var execution = new PlanExecution(new(actorSeat, actorRoom), period, candidates, busy);
        // DEVIATION: original consumes a queued request after reactive failure, before checking ordinary eligibility; now also applies the actor's readiness and reservation checks. Reason: a queued action must not interrupt a held AAReborn routine.
        if (ExecuteQueuedAauPlan(execution) is { } queuedPrompt)
            return queuedPrompt;

        if (_planner.Plan(
            actorSeat,
            actorRoom,
            period,
            _class,
            candidates,
            _social,
            subjects) is not { } plan)
        {
            // Degenerate coefficient tables resume selection next frame without forcing a different branch.
            return false;
        }

        return ExecutePlan(plan, execution);
    }

    private int Draw()
    {
        if (_sharedDraw is not null)
        {
            return _sharedDraw();
        }

        return CampusRandom.Draw();
    }
}
