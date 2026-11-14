using Godot;

internal sealed partial class CampusConversationLines
{
    private const int InitiatedDateGreetingRow = 3;
    private const int ReceivedDateGreetingRow = 448;
    private const int NativeDateOutcome0 = 0;
    private const int DateOutcome0Row = 230;
    private const int OtherDateOutcomeRow = 229;
    private const int DateResultCueOffset = 8;

    // 45A350 forwards activity byte 19 as the greeting role and byte 28 as the result phase.
    // In 460CF0, action 103 chooses these rows directly from each personality's original list.
    internal CampusConversationLine[] DateGreeting(int seat, bool initiatedGreeting)
    {
        int computedSeat = seat;
        int computedIndex = initiatedGreeting ? InitiatedDateGreetingRow : ReceivedDateGreetingRow;

        return Read(computedSeat, computedIndex, null);
    }

    internal CampusConversationLine[] DateResult(int seat, int outcome)
    {
        int computedSeat2 = seat;
        int computedIndex2 = outcome == NativeDateOutcome0 ? DateOutcome0Row : OtherDateOutcomeRow;

        return Read(computedSeat2, computedIndex2, null);
    }

    // 5ABB90 plays category-one slot outcome+8. 4EFE10 loads those slots from dse_00_%02d.wav.
    internal static AudioStream? DateResultCue(int outcome)
    {
        global::Assets receiverInstance = Assets.Instance;
        string computedName = $"dse_00_{outcome + DateResultCueOffset:00}.wav";

        return receiverInstance.Sound(computedName);
    }
}
