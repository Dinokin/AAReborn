using AAReborn.Formats.Original;
using System.Text;

namespace AAReborn.Content.Original;

internal sealed record OriginalDialogueCondition(int Action, string Role, string[] Conditions, int Row);
internal sealed record OriginalLowTalkRow(string Role, string[] Conditions, string Female, string Male)
{
    internal int Action
    {
        get; init;
    }
    internal int Response
    {
        get; init;
    }
}

internal static class OriginalConversationTables
{
    private const string Pack = "jg2p00_00_00";
    private const string VoiceCueFile = "jg2_05_00_000.lst";
    internal const int AnyReactionResponse = -1;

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

    internal static IEnumerable<OriginalLowTalkRow> ReadLowTalk(Func<string, string, byte[]?> readMember)
    {
        foreach (var columns in OriginalTableFormat.ReadDialogueRows(readMember(Pack, "LowTalk.lst")))
        {
            if (columns.Length <= (int)LowTalkColumn.Male || !int.TryParse(columns[(int)LowTalkColumn.Action], out int action))
                continue;

            int response = AnyReactionResponse;
            string responseField = columns[(int)LowTalkColumn.Response];
            if (responseField != "-" && !int.TryParse(responseField, out response))
                continue;

            yield return new(columns[(int)LowTalkColumn.Role], columns[(int)LowTalkColumn.Conditions].Split(','), columns[(int)LowTalkColumn.Female], columns[(int)LowTalkColumn.Male])
            {
                Action = action,
                Response = response
            };
        }
    }

    internal static IEnumerable<OriginalDialogueCondition> ReadConditions(Func<string, string, byte[]?> readMember, Func<string, string, byte[]?> readRegistered, string file = "TalkCondition.lst")
    {
        foreach (var columns in ReadSharedRows(file, readMember, readRegistered))
        {
            if (columns.Length <= (int)ConditionColumn.Row ||
                !int.TryParse(columns[(int)ConditionColumn.Action], out int action) ||
                !int.TryParse(columns[(int)ConditionColumn.Row], out int row))
                continue;

            yield return new(action, columns[(int)ConditionColumn.Role], columns[(int)ConditionColumn.Conditions].Split(','), row);
        }
    }

    internal static string[][] ReadSharedRows(string file, Func<string, string, byte[]?> readMember, Func<string, string, byte[]?> readRegistered)
    {
        return OriginalTableFormat.ReadDialogueRows(readMember(Pack, file) ?? readRegistered("jg2p00_", file)).ToArray();
    }

    internal static string? ReadPublicVoiceFile(int row, Func<string, string, byte[]?> readMember)
    {
        string? file = OriginalTableFormat.ReadLines(readMember(Pack, VoiceCueFile)).Skip(row).FirstOrDefault()?.TrimEnd('\0');

        return file?.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) == true ? file : null;
    }

    internal static string? ReadEncounterProposalFile(Func<string, string, byte[]?> readMember)
    {
        const int proposalRow = 8;
        if (readMember(Pack, VoiceCueFile) is not { } bytes)
            return null;

        var rows = Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.TrimEntries);

        return proposalRow < rows.Length && rows[proposalRow].EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? rows[proposalRow] : null;
    }
}
