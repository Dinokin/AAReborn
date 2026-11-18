internal sealed partial class CampusConversationLines
{
    private const int MinimumGroupLineFields = 2;
    private const int NoGroupLineClip = -1;

    internal static CampusConversationLine? GroupLine(
        ClassData details,
        int personality,
        int dialogueRowIndex,
        int? subject)
    {
        if (personality < 0)
        {
            return null;
        }
        // 59DEA0 selects the group speaker's one-line table. 59D960 substitutes the introduced classmate.
        global::System.FormattableString groupDialogueFileTemplate = $"jg2_03_00_{personality:D3}.lst";
        string groupDialogueFile = FormattableString.Invariant(groupDialogueFileTemplate);
        string? expansionPackPrefix = personality >= GameSettings.BasePersonalityCount ? "jg2p00_00_" : null;
        var rows = Rows(groupDialogueFile,
            expansionPackPrefix);
        if ((uint)dialogueRowIndex >= rows.Length || rows[dialogueRowIndex].Length < MinimumGroupLineFields || rows[dialogueRowIndex][1] is "" or "-1")
        {
            return null;
        }

        var dialogueFields = rows[dialogueRowIndex];
        string caption = dialogueFields[1];
        if (subject is { } seat && details.Roster.TryGetValue(seat, out var member))
        {
            caption = caption.Replace("@", member.Family, StringComparison.Ordinal);
        }

        return new CampusConversationLine(caption, dialogueFields[0], NoGroupLineClip);
    }
}
