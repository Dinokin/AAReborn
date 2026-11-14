internal sealed partial class CampusConversationLines
{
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
        var rows = Rows(FormattableString.Invariant($"jg2_03_00_{personality:D3}.lst"),
            personality >= GameSettings.BasePersonalityCount ? "jg2p00_00_" : null);
        if ((uint)index >= rows.Length || rows[index].Length < 2 || rows[index][1] is "" or "-1")
        {
            return null;
        }

        var fields = rows[index];
        string caption = fields[1];
        if (subject is { } seat && details.Roster.TryGetValue(seat, out var member))
        {
            caption = caption.Replace("@", member.Family, StringComparison.Ordinal);
        }

        return new CampusConversationLine(caption, fields[0], -1);
    }
}
