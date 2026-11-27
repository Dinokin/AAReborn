using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly NpcPlanner _planner;
    private readonly Dictionary<int, double> _ready = [];

    internal void Update(
        double delta,
        CampusPeriod period,
        float movementScale,
        int playerRoom)
    {
        bool autoPlayerEnabled = GameSession.EffectiveAutoPlayer;
        SyncAutoPlayer(autoPlayerEnabled);
        var schoolDay = _world.SchoolDay;
        if (schoolDay.Period != period)
        {
            _world.SetPeriod(period);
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
        UpdateActionMotion(delta);

        int player = _class.PlayerSeat;
        // 55BA10 shuffles the full roster on every active update, including the manual
        // player's slot, before eligibility checks. Individual timers gate new plans.
        var order = _class.Roster.Keys.ToArray();
        CampusRandom.Shuffle(order, Draw);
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
            if (_world.Location(actorSeat) is not { } location || location.Room is >= PublicActivityRoomLimit and <= LastFollowerTimeoutPausedRoom)
            {
                continue;
            }

            // AA2 expires idle in 56E430 before 517C80 can extend it, after the perception pass.
            bool idlePoseActive = UpdateIdleGreetingPose(actorSeat);
            TryEveningAcknowledgement(actorSeat, location.Room);

            // An unoccupied wanderer can notice a pair without first finishing
            // its walk (553220 excludes paired state 7, not locomotion).
            bool unpairedWander = _routines.TryGetValue(actorSeat, out var wanderingRoutine) && !wanderingRoutine.AutomaticPartingDeparture && !wanderingRoutine.PublicReactionEscape && wanderingRoutine.Plan.Action == (int)CampusAction.None &&
                !wanderingRoutine.Plan.TargetSeat.HasValue &&
                wanderingRoutine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local or RoutineStage.Acting;
            bool unpairedLink = _routines.TryGetValue(actorSeat, out var observationLink) && OrdinaryLinkCanReact(observationLink);
            if ((!busy.Contains(actorSeat) || unpairedWander || unpairedLink || CanReactDuringContactPursuit(ReadAiActivity(actorSeat))) &&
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
            bool reacted = idleReaction is { } idleToken
                ? DispatchIdleObservationReaction(actorSeat, location.Room, idleToken, busy)
                : TryPlanPublicReaction(actorSeat, delta, busy);
            if (reacted)
            {
                InitializePendingOrdinaryLink(actorSeat);
                if (_publicReactionPromptOpened)
                {
                    break;
                }

                continue;
            }
            bool linkedOrdinary = _routines.TryGetValue(actorSeat, out var linked) && OrdinaryLinkCanPlan(linked);
            if (idlePoseActive)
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
            foreach (int candidate in _world.Locations.Keys)
            {
                if (!IsManualPlayer(candidate) && _world.Location(candidate) is { } candidateLocation)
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

    private void TryEveningAcknowledgement(int actorSeat, int room)
    {
        if (_period != CampusPeriod.Evening || !_routines.TryGetValue(actorSeat, out var routine) ||
            routine.Plan is not { Action: (int)CampusAction.None, TargetSeat: null, Room: AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom } ||
            routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Departing) ||
            !_aggregatePerceivedSeats.TryGetValue(actorSeat, out var perceived) || !perceived.Contains(_class.PlayerSeat))
            return;

        var activity = ReadControllerActivity(actorSeat);
        // The final station exit is still part of the home-bound travel.
        bool travellingHome = activity.AiState == (int)CampusAiState.RoomTravel ||
            routine.Stage == RoutineStage.Departing && room == (int)CampusRoom.Station && activity.AiState == (int)CampusAiState.Unknown;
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

    private bool Plan(
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        List<NpcCandidate> subjects,
        HashSet<int> busy)
    {
        List<NpcCandidate> candidates = [];
        foreach (var candidate in subjects)
        {
            if (candidate.Seat == actorSeat || IsManualPlayer(candidate.Seat) && PlayerPrompt is null)
                continue;

            if (IsAvailableOrdinaryTarget(candidate.Seat, busy))
                candidates.Add(candidate);
            else if (IsAvailableOrdinaryTarget(candidate.Seat, busy, allowPursuit: true))
                candidates.Add(candidate with { RequiresContactPursuit = true });
        }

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

        if (CampusGroupRules.Supports(plan.Action))
            candidates.RemoveAll(candidate => candidate.RequiresContactPursuit);

        return ExecutePlan(plan, new(new(actorSeat, actorRoom), period, candidates, busy));
    }

    private int Draw()
    {
        if (_callbacks.Draw is { } draw)
        {
            return draw();
        }

        return CampusRandom.Draw();
    }
}
