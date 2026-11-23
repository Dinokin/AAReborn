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
        bool autoPlayer = CampusSocialRules.AdditionalFlag("pc_auto_mode");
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

            _routines.Remove(candidate);
            var summonedTravelPlan = new NpcPlan((int)CampusAction.None, null, destinationRoom);
            var routine = new Routine(candidate, summonedTravelPlan, running: true)
            {
                Stage = RoutineStage.PendingRoute,
            };
            _social.RecordEncounterObserverSummons(candidate);

            _routines[candidate] = routine;
            busy.Add(candidate);
        }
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
