internal sealed partial class CampusSocialState
{
    internal void RecordEncounterReactionPrelude(int observer, int firstObservedSeat, int secondObservedSeat)
    {
        const int summonsEvent = 55;
        const int noticedSummonsEvent = 56;
        var actor = _actors[observer];
        if (actor.Events(summonsEvent).Any())
        {
            actor.RecordEvent(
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
        switch ((EncounterContinuationOperation)reactionToken)
        {
            case EncounterContinuationOperation.Watch:
                historyType = watchEvent;
                break;
            case EncounterContinuationOperation.React:
                historyType = reactEvent;
                historyValue = continuation ? 1 : 0;
                break;
            case EncounterContinuationOperation.Escape when continuation:
                historyType = escapeEvent;
                break;
            case EncounterContinuationOperation.Ignore when !continuation:
                historyType = ignoreEvent;
                break;
            case EncounterContinuationOperation.None:
            case EncounterContinuationOperation.Escape:
            case EncounterContinuationOperation.Ignore:
            default:
                return;
        }

        _actors[observer].RecordEvent(
            historyType,
            historyValue,
            firstObservedSeat,
            secondObservedSeat);
    }
}
