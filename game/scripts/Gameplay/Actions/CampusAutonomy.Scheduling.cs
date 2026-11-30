using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly NpcPlanner _planner;
    private readonly Dictionary<int, double> _ready = [];
    private readonly List<int> _planningOrder = [];
    private readonly HashSet<int> _ineligiblePlanners = [];
    private NpcPlanner.PlanningWork? _planning;
    private Task? _discardedScore;
    private int _planningGeneration;

    internal void Update(double delta, CampusPeriod period, float movementScale, int playerRoom)
    {
        var autoPlayerEnabled = GameSession.EffectiveAutoPlayer;
        SyncAutoPlayer(autoPlayerEnabled);
        var schoolDay = _world.SchoolDay;
        if (schoolDay.Period != period)
        {
            ClearPlanning();
            _world.SetPeriod(period);
        }

        InitializeLunchWithdrawal(period);
        // 55BA10 latches classroom entry until the daily reset in 519FD0.
        foreach (var actorSeat in _class.Roster.Keys)
            if (TryTargetLocation(actorSeat, out var location) && location.Room == (int)CampusRoom.Classroom)
                schoolDay.RecordClassroomVisit(actorSeat);

        if (!CampusSchedule.IsFreeTime(period) || delta <= 0) return;

        _period = period;
        _movementScale = movementScale;
        _clock += delta;
        _publicContactFrameMilliseconds = delta * CampusMillisecondsPerSecond;
        UpdateActionMotion(delta);

        var player = _class.PlayerSeat;
        // 55BA10 shuffles the full roster on every active update, including the manual
        // player's slot, before eligibility checks. Individual timers gate new plans.
        var order = _class.Roster.Keys.ToArray();
        CampusRandom.Shuffle(order, Draw);
        _ineligiblePlanners.Clear();
        bool submittedPlan = false;
        if (_discardedScore is { IsCompleted: true })
            _discardedScore = null;
        foreach (var actorSeat in order)
        {
            _ineligiblePlanners.Add(actorSeat);
            if (_lunchWithdrawn.Contains(actorSeat))
                continue;

            if (UpdatePublicContactSeat(actorSeat))
                continue;

            if (_routines.TryGetValue(actorSeat, out var routine) && !IsManualRoutineHeld(routine) &&
                !IsPairedControllerRoutine(routine))
                UpdateRoutine(routine, 0);
            if (IsManualInteractionReserved(actorSeat))
                continue;

            if (IsManualPlayer(actorSeat))
                continue;
            // A preceding handler can end a pair or cross a doorway. Later
            // actors must see those new reservations and current room IDs.
            var busy = ReservedSeats();
            if (_world.Location(actorSeat) is not { } location || location.Room is >= PublicActivityRoomLimit and <= LastFollowerTimeoutPausedRoom)
                continue;

            // AA2 expires idle in 56E430 before 517C80 can extend it, after the perception pass.
            var idlePoseActive = UpdateIdleGreetingPose(actorSeat, busy.Contains(actorSeat));
            TryEveningAcknowledgement(actorSeat, location.Room);

            // An unoccupied wanderer can notice a pair without first finishing
            // its walk (553220 excludes paired state 7, not locomotion).
            var unpairedWander = _routines.TryGetValue(actorSeat, out var wanderingRoutine) && wanderingRoutine is { AutomaticPartingDeparture: false, PublicReactionEscape: false } && wanderingRoutine.Plan.Action == (int)CampusAction.None &&
                                 !wanderingRoutine.Plan.TargetSeat.HasValue && wanderingRoutine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local or RoutineStage.Acting;
            var unpairedLink = _routines.TryGetValue(actorSeat, out var observationLink) && OrdinaryLinkCanReact(observationLink);
            if ((!busy.Contains(actorSeat) || unpairedWander || unpairedLink || CanReactDuringContactPursuit(ReadAiActivity(actorSeat))) && (PlanEncounterContinuation(actorSeat, busy) || PlanEncounterObservation(actorSeat, busy)))
                continue;

            if (_routines.TryGetValue(actorSeat, out var planningLink) && planningLink.Plan.Action == StalkFromAfarAction && planningLink.OrdinaryLink is { } planningState)
                planningState.ControllerTarget = null; //517C80 clears158 before priority/ordinary planning.

            var idleReaction = SelectIdleObservationReaction(actorSeat, location.Room, busy);
            if (idleReaction.HasValue)
                _publicReactionPromptOpened = false;
            var reacted = idleReaction is { } idleToken
                ? DispatchIdleObservationReaction(actorSeat, location.Room, idleToken, busy)
                : TryPlanPublicReaction(actorSeat, delta, busy);
            if (reacted)
            {
                InitializePendingOrdinaryLink(actorSeat);
                if (_publicReactionPromptOpened) break;

                continue;
            }

            var linkedOrdinary = _routines.TryGetValue(actorSeat, out var linked) && OrdinaryLinkCanPlan(linked);
            if (idlePoseActive)
            {
                InitializePendingOrdinaryLink(actorSeat);

                continue;
            }

            if ((busy.Contains(actorSeat) && !linkedOrdinary) || _clock < _ready.GetValueOrDefault(actorSeat))
            {
                InitializePendingOrdinaryLink(actorSeat);
                continue;
            }

            _ineligiblePlanners.Remove(actorSeat);
            // DEVIATION: original completes ordinary choices during the shuffled pass; now ready NPCs can act on subsequent physics ticks. Reason: coefficient scoring runs off-thread in submission order.
            if (!_planningOrder.Contains(actorSeat))
                _planningOrder.Add(actorSeat);
            var actor = new NpcCandidate(actorSeat, location.Room);
            if (_planningOrder[0] != actorSeat || _planning is null && submittedPlan || !PlanningTurnReady(actor, period))
            {
                InitializePendingOrdinaryLink(actorSeat);
                continue;
            }

            var subjects = new List<NpcCandidate>();
            foreach (var candidate in _world.Locations.Keys)
                if (!IsManualPlayer(candidate) && _world.Location(candidate) is { } candidateLocation)
                {
                    var subject = new NpcCandidate(candidate, candidateLocation.Room);
                    subjects.Add(subject);
                }

            if (IsManualPlayer(player) && playerRoom is >= 0 and < PublicActivityRoomLimit && _class.Roster.ContainsKey(player))
            {
                var playerSubject = new NpcCandidate(player, playerRoom);
                subjects.Add(playerSubject);
            }

            submittedPlan |= _planning is null;
            if (Plan(actor, period, subjects, busy))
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
        if (_period != CampusPeriod.Evening || !_routines.TryGetValue(actorSeat, out var routine) ||
            routine.Plan is not { Action: (int)CampusAction.None, TargetSeat: null, Room: AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom } ||
            routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Departing) ||
            !_aggregatePerceivedSeats.TryGetValue(actorSeat, out var perceived) || !perceived.Contains(_class.PlayerSeat))
            return;

        var activity = ReadControllerActivity(actorSeat);
        // The final station exit is still part of the home-bound travel.
        var travellingHome = activity.AiState == (int)CampusAiState.RoomTravel ||
                             (routine.Stage == RoutineStage.Departing && room == (int)CampusRoom.Station && activity.AiState == (int)CampusAiState.Unknown);
        if (activity.ActionId == (int)CampusAction.None && travellingHome && _social.TryRecordEveningAcknowledgement(actorSeat, _class.PlayerSeat))
            PlayPublicVoiceCue(actorSeat, room, CampusLowTalk.PublicVoiceCue.EveningAcknowledgement);
    }

    private static bool CanReactDuringContactPursuit(CampusAiActivity activity)
    {
        // 517B60 lets an ordinary contact approach yield to a reaction.
        return activity is
        {
            AiState: (int)CampusAiState.ContactPursuit,
            ActionId: not ((int)CampusAction.SpecialDoorEncounter or (int)CampusAction.PromisedDate),
            HasGroupEncounterPairContext: false,
            PreserveActivity: false,
            InteractionLocked: false
        };
    }

    private bool PlanningTurnReady(NpcCandidate actor, CampusPeriod period)
    {
        if (_planning is not { } work)
            return true;

        var inputs = work.Inputs;
        if (inputs.Actor == actor && inputs.Period == period && inputs.Details.PlayerSeat == _class.PlayerSeat && SameRoster(inputs))
            return work.Advance();

        FinishPlanningTurn();

        return false;
    }

    private bool Plan(NpcCandidate actor, CampusPeriod period, List<NpcCandidate> subjects, HashSet<int> busy)
    {
        var (actorSeat, actorRoom) = actor;
        List<NpcCandidate> candidates = [];
        foreach (var candidate in subjects)
        {
            if (candidate.Seat == actorSeat || (IsManualPlayer(candidate.Seat) && PlayerPrompt is null))
                continue;

            if (IsAvailableOrdinaryTarget(candidate.Seat, busy))
                candidates.Add(candidate);
            else if (IsAvailableOrdinaryTarget(candidate.Seat, busy, true))
                candidates.Add(candidate with { RequiresContactPursuit = true });
        }

        var current = new NpcPlanner.PlanningInputs(actor, period, _class, _social) { Candidates = candidates, Subjects = subjects };
        if (_planning is null)
        {
            if (_discardedScore is { IsCompleted: false } discarded)
                Task.WhenAny(discarded).GetAwaiter().GetResult();

            _discardedScore = null;
            _planning = _planner.BeginPlanning(current);
        }

        var work = _planning;
        var inputs = work.Inputs;
        if (!work.Completed)
            return false;

        FinishPlanningTurn();
        var selected = work.Result;
        if (!work.PreferencesMatch(_planner) || selected is { } choice && (!StillAvailable(choice) || !work.StillEligible(_planner, current, choice)))
            return false;

        work.Commit(_planner, _social);
        if ((selected ?? _social.Modules?.ConsumeForcedNpcPlan(actorSeat, actorRoom)) is not { } plan)
            return false;

        if (_social.Modules is { } modules)
        {
            int generation = _planningGeneration;
            if (modules.ReviseNpcPlan(actorSeat, plan, actorRoom, Draw) is not { } revised || generation != _planningGeneration)
                return false;

            plan = revised;
        }

        if (CampusGroupRules.Supports(plan.Action))
            candidates.RemoveAll(static candidate => candidate.RequiresContactPursuit);

        return ExecutePlan(plan, new PlanExecution(new NpcCandidate(actorSeat, actorRoom), period, candidates, busy));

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

            return candidates.Exists(AvailableTarget);

            bool AvailableTarget(NpcCandidate candidate)
            {
                return candidate.Seat == target && (!candidate.RequiresContactPursuit || IsPublicContactPursuitAction(choice.Action));
            }
        }

        bool SameRoom(int seat)
        {
            if (seat == actorSeat)
                return true;

            foreach (var previous in inputs.Subjects!)
                if (previous.Seat == seat)
                    return subjects.Contains(previous);

            return false;
        }
    }

    private bool SameRoster(NpcPlanner.PlanningInputs inputs)
    {
        if (inputs.Details.Roster.Count != _class.Roster.Count)
            return false;

        foreach (var (seat, former) in inputs.Details.Roster)
            if (!_class.Roster.TryGetValue(seat, out var current) || current.CharacterId != former.CharacterId || current.Club != former.Club || current.Gender != former.Gender)
                return false;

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

    private int Draw()
    {
        if (_callbacks.Draw is { } draw) return draw();

        return CampusRandom.Draw();
    }
}
