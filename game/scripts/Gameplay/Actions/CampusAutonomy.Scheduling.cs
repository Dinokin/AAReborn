using AAReborn.Characters;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly HashSet<int> _ineligiblePlanners = [];
    private readonly NpcPlanner _planner;
    private readonly List<int> _planningOrder = [];
    private readonly Dictionary<int, double> _ready = [];

    private readonly HashSet<int> _scheduledBusySeats = new(GameSession.SeatCount);
    private Task? _discardedScore;
    private NpcPlanner.PlanningWork? _planning;
    private int _planningGeneration;

    internal void Update(double delta, CampusPeriod period, float movementScale, int playerRoom)
    {
        bool autoPlayerEnabled = GameSession.EffectiveAutoPlayer;
        SyncAutoPlayer(autoPlayerEnabled);
        CampusSchoolDay schoolDay = _world.SchoolDay;

        if (schoolDay.Period != period)
        {
            ClearPlanning();
            _world.SetPeriod(period);
        }

        InitializeLunchWithdrawal(period);

        // 55BA10 latches classroom entry until the daily reset in 519FD0.
        foreach (int actorSeat in _class.Roster.Keys)
        {
            if (TryTargetLocation(actorSeat, out CampusActorLocation location) && location.Room == (int)CampusRoom.Classroom)
                schoolDay.RecordClassroomVisit(actorSeat);
        }

        if (!CampusSchedule.IsFreeTime(period) || delta <= 0)
            return;

        _period = period;
        _movementScale = movementScale;
        Clock += delta;
        _publicContactFrameMilliseconds = delta * CampusMillisecondsPerSecond;
        UpdateActionMotion(delta);

        int player = _class.PlayerSeat;
        // 55BA10 shuffles the full roster on every active update, including the manual
        // player's slot, before eligibility checks. Individual timers gate new plans.
        Span<int> order = stackalloc int[_class.Roster.Count];
        var slot = 0;

        foreach (int seat in _class.Roster.Keys)
            order[slot++] = seat;

        CampusRandom.ShuffleSpan(order, _draw);
        _ineligiblePlanners.Clear();
        var submittedPlan = false;

        if (_discardedScore is { IsCompleted: true })
            _discardedScore = null;

        foreach (int actorSeat in order)
        {
            _ineligiblePlanners.Add(actorSeat);

            if (_lunchWithdrawn.Contains(actorSeat))
                continue;

            if (UpdatePublicContactSeat(actorSeat))
                continue;

            if (_routines.TryGetValue(actorSeat, out Routine? routine) && !IsManualRoutineHeld(routine) && !IsPairedControllerRoutine(routine))
                UpdateRoutine(routine, 0);

            if (_manualInteractionSeats.Contains(actorSeat))
                continue;

            if (IsManualPlayer(actorSeat))
                continue;

            if (_world.Location(actorSeat) is not { } location || location.Room is >= PublicActivityRoomLimit and <= LastFollowerTimeoutPausedRoom)
                continue;

            // A preceding handler can end a pair or cross a doorway. Later
            // actors must see those new reservations and current room IDs.
            HashSet<int> busy = _scheduledBusySeats;
            FillReservedSeats(busy);

            // AA2 expires idle in 56E430 before 517C80 can extend it, after the perception pass.
            bool idlePoseActive = UpdateIdleGreetingPose(actorSeat, busy.Contains(actorSeat));
            TryEveningAcknowledgement(actorSeat, location.Room);

            // An unoccupied wanderer can notice a pair without first finishing
            // its walk (553220 excludes paired state 7, not locomotion).
            _routines.TryGetValue(actorSeat, out Routine? observationRoutine);
            bool unpairedWander = observationRoutine is { AutomaticPartingDeparture: false, PublicReactionEscape: false, Plan: { Action: (int)CampusAction.None, TargetSeat: null } } && observationRoutine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local or RoutineStage.Acting;
            bool unpairedLink = observationRoutine is not null && OrdinaryLinkCanReact(observationRoutine);

            if ((!busy.Contains(actorSeat) || unpairedWander || unpairedLink || CanReactDuringContactPursuit(ReadAiActivity(actorSeat))) && (PlanEncounterContinuation(actorSeat, busy) || PlanEncounterObservation(actorSeat, busy)))
                continue;

            if (_routines.TryGetValue(actorSeat, out Routine? planningLink) && planningLink.Plan.Action == StalkFromAfarAction && planningLink.OrdinaryLink is { } planningState)
                planningState.ControllerTarget = null; //517C80 clears158 before priority/ordinary planning.

            NpcReactionToken? idleReaction = SelectIdleObservationReaction(actorSeat, location.Room, busy);

            if (idleReaction.HasValue)
                _publicReactionPromptOpened = false;

            bool reacted = idleReaction is { } idleToken ? DispatchIdleObservationReaction(actorSeat, location.Room, idleToken, busy) : TryPlanPublicReaction(actorSeat, delta, busy);

            if (reacted)
            {
                InitializePendingOrdinaryLink(actorSeat);

                if (_publicReactionPromptOpened)
                    break;

                continue;
            }

            bool linkedOrdinary = _routines.TryGetValue(actorSeat, out Routine? linked) && OrdinaryLinkCanPlan(linked);

            if (idlePoseActive)
            {
                InitializePendingOrdinaryLink(actorSeat);

                continue;
            }

            if ((busy.Contains(actorSeat) && !linkedOrdinary) || Clock < _ready.GetValueOrDefault(actorSeat))
            {
                InitializePendingOrdinaryLink(actorSeat);

                continue;
            }

            _ineligiblePlanners.Remove(actorSeat);
            var actor = new NpcCandidate(actorSeat, location.Room);
            bool moduleReplacement = _social.Modules?.HasReplacementNpcPlan(actorSeat) == true;

            if (!moduleReplacement)
            {
                // DEVIATION: original completes ordinary choices during the shuffled pass; now ready NPCs can act on subsequent physics ticks. Reason: coefficient scoring runs off-thread in submission order.
                if (!_planningOrder.Contains(actorSeat))
                    _planningOrder.Add(actorSeat);

                if (_planningOrder[0] != actorSeat || (_planning is null && submittedPlan) || !PlanningTurnReady(actor, period))
                {
                    InitializePendingOrdinaryLink(actorSeat);

                    continue;
                }
            }

            var subjects = new List<NpcCandidate>();

            foreach ((int candidate, CampusActorLocation candidateLocation) in _world.Locations)
            {
                if (!IsManualPlayer(candidate))
                    subjects.Add(new NpcCandidate(candidate, candidateLocation.Room));
            }

            if (IsManualPlayer(player) && playerRoom is >= 0 and < PublicActivityRoomLimit && _class.Roster.ContainsKey(player))
            {
                var playerSubject = new NpcCandidate(player, playerRoom);
                subjects.Add(playerSubject);
            }

            submittedPlan |= !moduleReplacement && _planning is null;

            if (Plan(new PlanningTurn(actor, period, moduleReplacement), subjects, busy))
                break;

            InitializePendingOrdinaryLink(actorSeat);
        }

        if (_planning is { } pending && _ineligiblePlanners.Contains(pending.Inputs.Actor.Seat))
            DiscardPlanning();

        _planningOrder.RemoveAll(_ineligiblePlanners.Contains);
        _social.UpdatePopularityCache();
    }

    private void TryEveningAcknowledgement(int actorSeat, int room)
    {
        if (_period != CampusPeriod.Evening || !_routines.TryGetValue(actorSeat, out Routine? routine) || routine.Plan is not { Action: (int)CampusAction.None, TargetSeat: null, Room: AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom } || routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Departing) || !_aggregatePerceivedSeats.TryGetValue(actorSeat, out int[]? perceived) || !perceived.Contains(_class.PlayerSeat))
            return;

        CampusAiActivity activity = ReadControllerActivity(actorSeat);
        // The final station exit is still part of the home-bound travel.
        bool travellingHome = activity.AiState == (int)CampusAiState.RoomTravel || (routine.Stage == RoutineStage.Departing && room == (int)CampusRoom.Station && activity.AiState == (int)CampusAiState.Unknown);

        if (activity.ActionId == (int)CampusAction.None && travellingHome && _social.TryRecordEveningAcknowledgement(actorSeat, _class.PlayerSeat))
            PlayPublicVoiceCue(actorSeat, room, CampusLowTalk.PublicVoiceCue.EveningAcknowledgement);
    }

    private static bool CanReactDuringContactPursuit(CampusAiActivity activity) =>
        // 517B60 lets an ordinary contact approach yield to a reaction.
        activity is
        {
            AiState: (int)CampusAiState.ContactPursuit,
            ActionId: not ((int)CampusAction.SpecialDoorEncounter or (int)CampusAction.PromisedDate),
            HasGroupEncounterPairContext: false,
            PreserveActivity: false,
            InteractionLocked: false
        };

    private bool PlanningTurnReady(NpcCandidate actor, CampusPeriod period)
    {
        if (_planning is not { } work)
            return true;

        NpcPlanner.PlanningInputs inputs = work.Inputs;

        if (inputs.Actor == actor && inputs.Period == period && inputs.Details.PlayerSeat == _class.PlayerSeat && SameRoster(inputs))
            return work.Advance();

        FinishPlanningTurn();

        return false;
    }

    private bool Plan(PlanningTurn turn, List<NpcCandidate> subjects, HashSet<int> busy)
    {
        (int actorSeat, int actorRoom) = turn.Actor;
        List<NpcCandidate> candidates = [];

        foreach (NpcCandidate candidate in subjects)
        {
            if (candidate.Seat == actorSeat || (IsManualPlayer(candidate.Seat) && PlayerPrompt is null))
                continue;

            switch (ClassifyOrdinaryTarget(candidate.Seat, busy, true))
            {
                case OrdinaryTargetAvailability.Ordinary:
                    candidates.Add(candidate);

                    break;
                case OrdinaryTargetAvailability.PursuitOnly:
                    candidates.Add(candidate with
                    {
                        RequiresContactPursuit = true
                    });

                    break;
                case OrdinaryTargetAvailability.Unavailable:
                    break;
            }
        }

        AauModuleSession? modules = _social.Modules;

        if (turn.ReplacesCancelledRoutine)
        {
            // DEVIATION: the native planner can inject a forced request after a failed choice. Consume a cancellation's paired request before ordinary planning so the worker cannot replace it.
            if (_planning?.Inputs.Actor.Seat == actorSeat)
                DiscardPlanning();

            _planningOrder.Remove(actorSeat);

            return modules!.ConsumeForcedNpcPlan(actorSeat, actorRoom) is { } replacement && StartPlan(replacement);
        }

        var current = new NpcPlanner.PlanningInputs(turn.Actor, turn.Period, _class, _social)
        {
            Candidates = candidates,
            Subjects = subjects
        };

        if (_planning is null)
        {
            if (_discardedScore is { IsCompleted: false } discarded)
                Task.WhenAny(discarded).GetAwaiter().GetResult();

            _discardedScore = null;
            _planning = _planner.BeginPlanning(current);
        }

        NpcPlanner.PlanningWork work = _planning;
        NpcPlanner.PlanningInputs inputs = work.Inputs;

        if (!work.Completed)
            return false;

        FinishPlanningTurn();
        NpcPlan? selected = work.Result;

        if (!work.PreferencesMatch(_planner) || (selected is { } choice && (!StillAvailable(choice) || !work.StillEligible(_planner, current, choice))))
            return false;

        work.Commit(_planner, _social);

        if ((selected ?? modules?.ConsumeForcedNpcPlan(actorSeat, actorRoom)) is not { } plan)
            return false;

        return StartPlan(plan);

        bool StartPlan(NpcPlan proposed)
        {
            if (modules is not null)
            {
                int generation = _planningGeneration;

                if (modules.ReviseNpcPlan(actorSeat, proposed, actorRoom, _draw) is not { } revised || generation != _planningGeneration)
                    return false;

                proposed = revised;
            }

            if (turn.ReplacesCancelledRoutine && ((proposed.TargetSeat is { } target && !CanContactTarget(target, proposed.Action)) || (proposed.AboutSeat is { } about && !HasSubject(about))))
                return false;

            if (CampusGroupRules.Supports(proposed.Action))
                candidates.RemoveAll(static candidate => candidate.RequiresContactPursuit);

            return ExecutePlan(proposed, new PlanExecution(turn.Actor, turn.Period, candidates, busy), !turn.ReplacesCancelledRoutine);
        }

        bool StillAvailable(NpcPlan choice)
        {
            if (choice.AboutSeat is { } about && !SameRoom(about))
                return false;

            if (choice.TargetSeat is not { } target)
                return true;

            if (!SameRoom(target))
                return false;

            if (choice.Action is StalkAction or StalkFromAfarAction)
                return true;

            return CanContactTarget(target, choice.Action);
        }

        bool CanContactTarget(int seat, int action)
        {
            foreach (NpcCandidate candidate in candidates)
            {
                if (candidate.Seat == seat)
                    return !candidate.RequiresContactPursuit || IsPublicContactPursuitAction(action);
            }

            return false;
        }

        bool HasSubject(int seat)
        {
            foreach (NpcCandidate subject in subjects)
            {
                if (subject.Seat == seat)
                    return true;
            }

            return false;
        }

        bool SameRoom(int seat)
        {
            if (seat == actorSeat)
                return true;

            foreach (NpcCandidate previous in inputs.Subjects!)
            {
                if (previous.Seat == seat)
                    return subjects.Contains(previous);
            }

            return false;
        }
    }

    private bool SameRoster(NpcPlanner.PlanningInputs inputs)
    {
        if (inputs.Details.Roster.Count != _class.Roster.Count)
            return false;

        foreach ((int seat, RosterMember former) in inputs.Details.Roster)
        {
            if (!_class.Roster.TryGetValue(seat, out RosterMember? current) || current.CharacterId != former.CharacterId || current.Club != former.Club || current.Gender != former.Gender)
                return false;
        }

        return true;
    }

    private void FinishPlanningTurn()
    {
        DiscardPlanning();
        _planningOrder.RemoveAt(0);
    }

    private void DiscardPlanning()
    {
        if (_planning?.OutstandingScore is { IsCompleted: false } score)
            _discardedScore = score;

        _planning = null;
    }

    private void ClearPlanning()
    {
        _planningGeneration++;
        DiscardPlanning();
        _planningOrder.Clear();
        _ineligiblePlanners.Clear();
    }

    private readonly record struct PlanningTurn(NpcCandidate Actor, CampusPeriod Period, bool ReplacesCancelledRoutine);
}