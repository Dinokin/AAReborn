internal sealed partial class CampusAutonomy
{
    private readonly record struct EncounterRoleFlags(bool Aggressor, bool Reluctant);
    private sealed record EncounterContinuation(int WinnerSeat, int OtherSeat);
    private readonly Dictionary<int, EncounterRoleFlags> _encounterRoleFlags = [];
    private readonly Dictionary<int, EncounterContinuation> _encounterContinuations = [];
    private readonly HashSet<int> _encounterReactionActors = [];

    private bool PlanEncounterContinuation(int observer, HashSet<int> busy)
    {
        if (!_encounterContinuations.TryGetValue(observer, out var continuation) ||
            !_actors.TryGetLocation(observer, out var actor))
        {
            return false;
        }

        var nearby = _class.Roster.Keys.Where(
            seat => seat != observer && TryTargetLocation(seat, out var location) && location.Room == actor.Room).ToArray();
        int? selected = _social.SelectEncounterContinuationOperation(
            observer,
            nearby,
            Draw);
        if (selected is not { } reactionToken)
        {
            return false;
        }

        var continuationChoice = new NpcReactionChoice(
            (int)NpcReactionCategory.EncounterContinuation,
            reactionToken,
            continuation.OtherSeat);
        if (reactionToken is (int)NpcReactionToken.Observe or (int)NpcReactionToken.ObserveAlternate && !TryTargetLocation(continuation.OtherSeat, out _))
        {
            return false;
        }

        PrepareEncounterReaction(observer, reactionToken);
        _social.ApplyEncounterObservation(
            reactionToken,
            observer,
            continuation.OtherSeat,
            NoActivitySeat,
            Draw,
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
            case NpcReactionToken.Remember:
                accepted = true;
                break;
            case NpcReactionToken.Escape:
                accepted = BeginPublicReactionEscape(
                    observer,
                    actor.Room,
                    continuationChoice,
                    busy);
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
        if (!accepted)
        {
            return false;
        }

        CompleteEncounterReaction(observer, reactionToken);

        return true;
    }

    private void CompleteEncounterReaction(int observer, int reactionToken)
    {
        _encounterContinuations.Remove(observer);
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
