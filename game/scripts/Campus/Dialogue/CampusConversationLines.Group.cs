internal sealed partial class CampusConversationLines
{
    private const int MinimumGroupLineFields = 2;
    private const int NoGroupLineClip = -1;

    internal static CampusConversationLine? GroupLine(
        ClassData details,
        int personality,
        int index,
        int? subject)
    {
        if (personality < 0)
        {
            return null;
        }
        // 59DEA0 selects the group speaker's one-line table. 59D960 substitutes the introduced classmate.
        global::System.FormattableString computedFormattable13 = $"jg2_03_00_{personality:D3}.lst";
        string computedFile = FormattableString.Invariant(computedFormattable13);
        string? computedExtraPacks = personality >= GameSettings.BasePersonalityCount ? "jg2p00_00_" : null;
        var rows = Rows(computedFile,
            computedExtraPacks);
        if ((uint)index >= rows.Length || rows[index].Length < MinimumGroupLineFields || rows[index][1] is "" or "-1")
        {
            return null;
        }

        var fields = rows[index];
        string caption = fields[1];
        if (subject is { } seat && details.Roster.TryGetValue(seat, out var member))
        {
            caption = caption.Replace("@", member.Family, StringComparison.Ordinal);
        }

        return new CampusConversationLine(caption, fields[0], NoGroupLineClip);
    }
}
