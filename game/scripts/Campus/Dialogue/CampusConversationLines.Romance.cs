using Godot;

internal sealed partial class CampusConversationLines
{
    private const int InitiatedDateGreetingRow = 3;
    private const int ReceivedDateGreetingRow = 448;
    private const int MinimumDateOutcomeTier = 0;
    private const int MinimumDateOutcomeReplyRow = 230;
    private const int OtherDateOutcomeRow = 229;
    private const int DateResultCueOffset = 8;

    // 45A350 forwards activity byte 19 as the greeting role and byte 28 as the result phase.
    // In 460CF0, action 103 chooses these rows directly from each personality's original list.
    internal CampusConversationLine[] DateGreeting(int speakerSeat, bool initiatedGreeting)
    {
        int greetingSpeakerSeat = speakerSeat;
        int greetingRowIndex = initiatedGreeting ? InitiatedDateGreetingRow : ReceivedDateGreetingRow;

        return Read(greetingSpeakerSeat, greetingRowIndex, null);
    }

    internal CampusConversationLine[] DateResult(int speakerSeat, int dateOutcomeTier)
    {
        int resultSpeakerSeat = speakerSeat;
        int resultRowIndex = dateOutcomeTier == MinimumDateOutcomeTier ? MinimumDateOutcomeReplyRow : OtherDateOutcomeRow;

        return Read(resultSpeakerSeat, resultRowIndex, null);
    }

    // 5ABB90 plays category-one slot outcome+8. 4EFE10 loads those slots from dse_00_%02d.wav.
    internal static AudioStream? DateResultCue(int dateOutcomeTier)
    {
        global::Assets soundAssets = Assets.Instance;
        string dateResultSoundFile = $"dse_00_{dateOutcomeTier + DateResultCueOffset:00}.wav";

        return soundAssets.Sound(dateResultSoundFile);
    }
}
