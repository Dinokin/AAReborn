internal sealed partial class CampusSocialState
{
    internal void RecordEncounterReactionPrelude(int observer, int first, int second)
    {
        const int summonsEvent = 55;
        const int noticedSummonsEvent = 56;
        var actor = _actors[observer];
        if (actor.Events(summonsEvent).Any())
        {
            actor.RecordEvent(
                noticedSummonsEvent,
                0,
                first,
                second);
        }
    }

    internal void RecordEncounterReactionHistory(
        int observer,
        int operation,
        int first,
        int second,
        bool continuation)
    {
        const int watchEvent = 52;
        const int reactEvent = 53;
        const int escapeEvent = 27;
        const int ignoreEvent = 54;
        int type;
        int value = 0;
        switch ((EncounterContinuationOperation)operation)
        {
            case EncounterContinuationOperation.Watch:
                type = watchEvent;
                break;
            case EncounterContinuationOperation.React:
                type = reactEvent;
                value = continuation ? 1 : 0;
                break;
            case EncounterContinuationOperation.Escape when continuation:
                type = escapeEvent;
                break;
            case EncounterContinuationOperation.Ignore when !continuation:
                type = ignoreEvent;
                break;
            case EncounterContinuationOperation.None:
            case EncounterContinuationOperation.Escape:
            case EncounterContinuationOperation.Ignore:
            default:
                return;
        }

        _actors[observer].RecordEvent(
            type,
            value,
            first,
            second);
    }
}
