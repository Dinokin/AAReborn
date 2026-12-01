using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal void RecordEncounterReactionPrelude(int observer, int firstObservedSeat, int secondObservedSeat)
    {
        const int summonsEvent = 55;
        const int noticedSummonsEvent = 56;
        var actor = _actors[observer];
        if (actor.Status.Events(summonsEvent).Any())
        {
            actor.Status.RecordEvent(
                noticedSummonsEvent,
                0,
                firstObservedSeat,
                secondObservedSeat);
        }
    }

    internal void RecordEncounterReactionHistory(
        int observer,
        int reactionToken,
        int firstObservedSeat,
        int secondObservedSeat,
        bool continuation)
    {
        const int watchEvent = 52;
        const int reactEvent = 53;
        const int escapeEvent = 27;
        const int ignoreEvent = 54;
        int historyType;
        int historyValue = 0;
        switch ((NpcReactionToken)reactionToken)
        {
            case NpcReactionToken.Observe:
                historyType = watchEvent;
                break;
            case NpcReactionToken.ObserveAlternate:
                historyType = reactEvent;
                historyValue = continuation ? 1 : 0;
                break;
            case NpcReactionToken.Escape when continuation:
                historyType = escapeEvent;
                break;
            case NpcReactionToken.Remember when !continuation:
                historyType = ignoreEvent;
                break;
            case NpcReactionToken.None:
            case NpcReactionToken.Escape:
            case NpcReactionToken.Remember:
            default:
                return;
        }

        _actors[observer].Status.RecordEvent(
            historyType,
            historyValue,
            firstObservedSeat,
            secondObservedSeat);
    }
}
