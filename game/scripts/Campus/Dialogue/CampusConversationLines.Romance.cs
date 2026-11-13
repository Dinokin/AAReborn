using Godot;

internal sealed partial class CampusConversationLines
{
    // 45A350 forwards activity byte 19 as the greeting role and byte 28 as the result phase.
    // In 460CF0, action 103 chooses these rows directly from each personality's original list.
    internal CampusConversationLine[] DateGreeting(int seat, bool initiatedGreeting)
    {
        return Read(seat, initiatedGreeting ? 3 : 448, null);
    }

    internal CampusConversationLine[] DateResult(int seat, int outcome)
    {
        return Read(seat, outcome == 0 ? 230 : 229, null);
    }

    // 5ABB90 plays category-one slot outcome+8. 4EFE10 loads those slots from dse_00_%02d.wav.
    internal static AudioStream? DateResultCue(int outcome)
    {
        return Assets.Instance.Sound($"dse_00_{outcome + 8:00}.wav");
    }
}
