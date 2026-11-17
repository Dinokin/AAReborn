internal sealed partial class CampusSocialState
{
    private const int ClassGreetingMaximumAge = 1;
    private const int ClassGreetingLoveAxis = 0;
    private const int ClassGreetingStrongLoveLevel = 0;
    private const int ClassGreetingHistoryValue = 0;

    private enum ClassGreetingHistory
    {
        WentToClassTogether = 32,
        CommentedOnClassTogether = 77,
    }

    internal bool BeginClassTogetherGreeting(int speakerSeat, int listenerSeat)
    {
        var speaker = _actors[speakerSeat];
        var listener = _actors[listenerSeat];
        int loveLevel = RelationshipLevel(speakerSeat, listenerSeat, ClassGreetingLoveAxis);
        if (speaker.HasLover(listenerSeat) || loveLevel == ClassGreetingStrongLoveLevel)
        {
            return false;
        }

        int commentHistory = (int)ClassGreetingHistory.CommentedOnClassTogether;
        if (HasHistorySeat(
            speakerSeat,
            commentHistory,
            ClassGreetingMaximumAge,
            listenerSeat))
        {
            return false;
        }

        int classHistory = (int)ClassGreetingHistory.WentToClassTogether;
        var recent = listener.Events(classHistory).LastOrDefault(
            entry => entry.Class <= ClassGreetingMaximumAge);
        if (recent is null)
        {
            return false;
        }

        // 461B0D checks the latest eligible class entry, not every earlier companion.
        foreach (byte seat in recent.Seats)
        {
            if (seat == speakerSeat || !_actors.TryGetValue(seat, out var companion) || companion.Gender == listener.Gender)
            {
                continue;
            }

            speaker.RecordEvent(commentHistory, ClassGreetingHistoryValue, listenerSeat);

            return true;
        }

        return false;
    }
}
