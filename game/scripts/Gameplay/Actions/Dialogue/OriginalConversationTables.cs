using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal sealed record OriginalDialogueCondition(int Action, string Role, string[] Conditions, int Row);

internal sealed record OriginalLowTalkRow(string Role, string[] Conditions, string Female, string Male)
{
    internal int Action { get; init; }

    internal int Response { get; init; }
}

internal static class OriginalConversationTables
{
    internal const int AnyReactionResponse = -1;

    internal static IEnumerable<OriginalLowTalkRow> ReadLowTalk(Func<string, string, byte[]?> readMember)
    {
        foreach (string[] columns in OriginalTableFormat.ReadDialogueRows(readMember(OriginalTableFiles.Play, "LowTalk.lst")))
        {
            if (columns.Length <= (int)LowTalkColumn.Male || !int.TryParse(columns[(int)LowTalkColumn.Action], out int action))
                continue;

            int response = AnyReactionResponse;
            string responseField = columns[(int)LowTalkColumn.Response];

            if (responseField != "-" && !int.TryParse(responseField, out response))
                continue;

            yield return new OriginalLowTalkRow(columns[(int)LowTalkColumn.Role], columns[(int)LowTalkColumn.Conditions].Split(','), columns[(int)LowTalkColumn.Female], columns[(int)LowTalkColumn.Male])
            {
                Action = action,
                Response = response
            };
        }
    }

    internal static IEnumerable<OriginalDialogueCondition> ReadConditions(byte[]? bytes)
    {
        foreach (string[] columns in OriginalTableFormat.ReadDialogueRows(bytes))
        {
            if (columns.Length <= (int)ConditionColumn.Row || !int.TryParse(columns[(int)ConditionColumn.Action], out int action) || !int.TryParse(columns[(int)ConditionColumn.Row], out int row))
                continue;

            yield return new OriginalDialogueCondition(action, columns[(int)ConditionColumn.Role], columns[(int)ConditionColumn.Conditions].Split(','), row);
        }
    }

    private enum LowTalkColumn
    {
        Action,
        Role,
        Response,
        Conditions,
        Female,
        Male
    }

    private enum ConditionColumn
    {
        Action,
        Role,
        Conditions,
        Row
    }
}