using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int GroupExcludedSpecialDoorEncounterAction = 102;
    private const int GroupExcludedPromisedDateAction = 103;
    private const int StalkAction = 106;

    private bool DispatchEncounterObserverTask(
        int observer,
        int observerRoom,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        switch ((NpcReactionToken)choice.Token)
        {
            case NpcReactionToken.Observe:
            case NpcReactionToken.ObserveAlternate:
                return BeginPublicFightObservation(
                    observer,
                    observerRoom,
                    choice,
                    busy);
            case NpcReactionToken.Gather:
                return BeginPublicReactionGather(
                    observer,
                    observerRoom,
                    choice,
                    busy);
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
                return BeginPublicReactionEscape(
                    observer,
                    observerRoom,
                    choice,
                    busy);
            case NpcReactionToken.None:
            case NpcReactionToken.Escape:
            case NpcReactionToken.FightIntervention:
            case NpcReactionToken.ContestConversation:
            case NpcReactionToken.ConversationIntervention:
            case NpcReactionToken.SummonTeacher:
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.Fight:
            case NpcReactionToken.PublicSlap:
            case NpcReactionToken.Remember:
            case NpcReactionToken.NoneAlternate:
            case NpcReactionToken.ContestEncounter:
            case NpcReactionToken.StopEncounter:
            case NpcReactionToken.JoinThreeCharacter:
            case NpcReactionToken.AlternatePartner:
            case NpcReactionToken.EncounterGroup:
            default:

                throw new ArgumentOutOfRangeException(nameof(choice));
        }
    }

    private void SummonEncounterObservers(int destinationRoom, NpcReactionChoice choice, HashSet<int> busy)
    {
        const int strongestLoveLevel = 0;
        bool useParticipantsOutgoingLove = choice.Token == (int)NpcReactionToken.OutgoingSummons;
        bool autoPlayer = GameSession.EffectiveAutoPlayer;
        var candidates = new List<int>();
        if (useParticipantsOutgoingLove)
        {
            foreach (int observedParticipantSeat in new[]
            {
                choice.TargetSeat,
                choice.OtherSeat ?? NoActivitySeat
            })
            {
                if (observedParticipantSeat < 0)
                {
                    continue;
                }

                for (int candidateSeat = 0; candidateSeat < GameSession.SeatCount; candidateSeat++)
                {
                    if (candidateSeat != _class.PlayerSeat && !candidates.Contains(candidateSeat) &&
                        _class.Roster.ContainsKey(candidateSeat) && _social.RelationshipLevel(observedParticipantSeat, candidateSeat, 0) == strongestLoveLevel)
                    {
                        candidates.Add(candidateSeat);
                    }
                }
            }
        }
        else
        {
            for (int candidateSeat = 0; candidateSeat < GameSession.SeatCount; candidateSeat++)
            {
                if (candidateSeat == choice.TargetSeat || candidateSeat == choice.OtherSeat || candidateSeat == _class.PlayerSeat && !autoPlayer ||
                    !_class.Roster.ContainsKey(candidateSeat))
                {
                    continue;
                }

                if (_social.RelationshipLevel(candidateSeat, choice.TargetSeat, 0) == strongestLoveLevel ||
                    choice.OtherSeat is { } otherObservedSeat && _social.RelationshipLevel(candidateSeat, otherObservedSeat, 0) == strongestLoveLevel)
                {
                    candidates.Add(candidateSeat);
                }
            }
        }

        foreach (int candidate in candidates)
        {
            if (!CanSummonEncounterObserver(candidate))
            {
                continue;
            }

            _social.RecordEncounterObserverSummons(candidate);
            QueueRoomSummons(candidate, destinationRoom, prepareRoute: false);
            busy.Add(candidate);
        }
    }

    private void QueueRoomSummons(int seat, int destinationRoom, bool prepareRoute)
    {
        _encounterRoleFlags.Remove(seat);
        _encounterContinuations.Remove(seat);
        if (_world.Location(seat) is { } location && location.Room == destinationRoom)
        {
            AcceptSameRoomSummons(seat);

            return;
        }

        var routine = new Routine(seat, new((int)CampusAction.None, null, destinationRoom), running: true);
        if (!prepareRoute || !PrepareLeg(routine))
            routine.Stage = RoutineStage.PendingRoute;

        _routines[seat] = routine;
    }

    private void AcceptSameRoomSummons(int seat)
    {
        // 573E20 consumes a request for the current room without initializing a path.
        if (!_routines.TryGetValue(seat, out var routine))
        {
            _ready[seat] = _clock;
            if (_idleGreetingPoses.TryGetValue(seat, out var pose))
                pose.Until = _clock;

            return;
        }

        routine.SummonsEndsMovement = routine.Stage is RoutineStage.Local or RoutineStage.Approach or RoutineStage.Following or RoutineStage.PendingRoute ||
            UsesPublicContactPursuit(routine) || routine.OrdinaryLink is { ActualTask: (int)OrdinaryLinkTask.Following };
        if (routine.OrdinaryLink is { ActualTask: (int)OrdinaryLinkTask.Travel } travel)
            routine.Plan = new((int)CampusAction.None, null, travel.Destination);
        else
            routine.Plan = new((int)CampusAction.None, routine.Plan.TargetSeat, routine.Plan.Room);

        routine.MotionActionId = (int)CampusAction.None;
        routine.RoomReaction = false;
        var motion = _world.Motion(seat);
        if (motion.Action != (int)CampusAction.None)
            _world.SetMotion(seat, motion with { Action = (int)CampusAction.None });
    }

    private bool CanSummonEncounterObserver(int candidateSeat)
    {
        const int firstSummonExcludedRoom = 40;
        const int lastSummonExcludedRoom = 60;
        if (IsManualPlayer(candidateSeat) || _world.Location(candidateSeat) is not { } location ||
            location.Room is >= firstSummonExcludedRoom and <= lastSummonExcludedRoom || _manualInteractionSeats.Contains(candidateSeat))
        {
            return false;
        }

        var activity = ReadAiActivity(candidateSeat);
        if (activity.IsEncounterActive || activity.InteractionLocked || activity.PreserveActivity || activity.HasGroupEncounterPairContext || activity.CanBeContacted == false ||
            activity.ActionId is GroupExcludedSpecialDoorEncounterAction or GroupExcludedPromisedDateAction)
        {
            return false;
        }

        return activity.AiState is (int)CampusAiState.Idle or (int)CampusAiState.LocalRoute or (int)CampusAiState.RoomTravel or (int)CampusAiState.ContactPursuit ||
            activity is { AiState: (int)CampusAiState.TargetTracking, ActionId: StalkAction } or { AiState: (int)CampusAiState.LookOnly, ActionId: StalkFromAfarAction };
    }
}
