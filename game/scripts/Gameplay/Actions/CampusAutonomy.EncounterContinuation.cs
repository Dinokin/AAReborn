using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    internal readonly record struct EncounterRoleFlags(bool Aggressor, bool Reluctant);
    internal sealed record EncounterContinuation(int WinnerSeat, int OtherSeat);
    private readonly Dictionary<int, EncounterRoleFlags> _encounterRoleFlags = [];
    private readonly Dictionary<int, EncounterContinuation> _encounterContinuations = [];
    private readonly HashSet<int> _encounterReactionActors = [];

    private bool PlanEncounterContinuation(int observer, HashSet<int> busy)
    {
        if (!_encounterContinuations.TryGetValue(observer, out var continuation) ||
            _world.Location(observer) is not { } actor)
        {
            return false;
        }

        var nearby = _class.Roster.Keys.Where(
            seat => seat != observer && TryTargetLocation(seat, out var location) && location.Room == actor.Room).ToArray();
        int? selected = _social.SelectEncounterContinuationOperation(
            observer,
            nearby,
            _draw);
        if (selected is not { } reactionToken)
        {
            return false;
        }

        var continuationChoice = new NpcReactionChoice(
            (int)NpcReactionCategory.EncounterContinuation,
            reactionToken,
            continuation.OtherSeat,
            NoActivitySeat);
        if (reactionToken is (int)NpcReactionToken.Observe or (int)NpcReactionToken.ObserveAlternate or (int)NpcReactionToken.Remember && !TryTargetLocation(continuation.OtherSeat, out _))
        {
            return false;
        }

        PrepareEncounterReaction(observer, reactionToken);
        _social.ApplyEncounterObservation(
            reactionToken,
            observer,
            continuation.OtherSeat,
            NoActivitySeat,
            _draw,
            reactionCategory: (int)NpcReactionCategory.EncounterContinuation);
        _social.RecordEncounterReactionHistory(
            observer,
            reactionToken,
            continuation.OtherSeat,
            continuation.WinnerSeat,
            continuation: true);
        bool accepted;
        switch ((NpcReactionToken)reactionToken)
        {
            case NpcReactionToken.None:
                accepted = true;
                break;
            case NpcReactionToken.Remember:
                // 593780 clears the paired pointer before 592D80 stores the selected seat.
                _publicReactions.CompletePairChoice(observer, continuationChoice);
                accepted = true;
                break;
            case NpcReactionToken.Escape:
                BeginPublicReactionEscape(
                    observer,
                    actor.Room,
                    continuationChoice,
                    busy);
                accepted = true;
                break;
            case NpcReactionToken.Observe:
            case NpcReactionToken.ObserveAlternate:
                accepted = DispatchEncounterObserverTask(
                    observer,
                    actor.Room,
                    continuationChoice,
                    busy);
                break;
            case NpcReactionToken.FightIntervention:
            case NpcReactionToken.ContestConversation:
            case NpcReactionToken.ConversationIntervention:
            case NpcReactionToken.Gather:
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
            case NpcReactionToken.SummonTeacher:
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.Fight:
            case NpcReactionToken.PublicSlap:
            case NpcReactionToken.NoneAlternate:
            case NpcReactionToken.ContestEncounter:
            case NpcReactionToken.StopEncounter:
            case NpcReactionToken.JoinThreeCharacter:
            case NpcReactionToken.AlternatePartner:
            case NpcReactionToken.EncounterGroup:
            default:

                throw new InvalidOperationException("Unknown native encounter continuation operation.");
        }
        ReleaseUnusedEncounterReaction(observer, reactionToken, accepted);
        if (accepted)
            _encounterContinuations.Remove(observer);

        return accepted;
    }

    private void ReleaseUnusedEncounterReaction(int observer, int token, bool accepted)
    {
        if (!accepted || token is (int)NpcReactionToken.None or (int)NpcReactionToken.NoneAlternate)
            _encounterReactionActors.Remove(observer);
    }

    private void PrepareEncounterReaction(int observer, int reactionToken)
    {
        if (reactionToken != (int)NpcReactionToken.Remember)
        {
            _encounterRoleFlags.Remove(observer);
            _encounterReactionActors.Add(observer);
        }
    }
}
