using System.Text;
using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal sealed record OriginalDialogueCondition(int Action, string Role, string[] Conditions, int Row);

internal sealed record OriginalLowTalkRow(string Role, string[] Conditions, string Female, string Male)
{
    internal int Action { get; init; }

    internal int Response { get; init; }
}

internal static class OriginalConversationTables
{
    internal const int CameraPresetCount = 15;
    internal const int CameraHeightCount = 3;
    internal const string Pack = "jg2p00_00_00";
    private const string VoiceCueFile = "jg2_05_00_000.lst";
    internal const int AnyReactionResponse = -1;

    internal static string? CameraFilename(ReadOnlySpan<byte> table, int preset, int speakerHeight, int listenerHeight)
    {
        if ((uint)preset >= CameraPresetCount || (uint)speakerHeight >= CameraHeightCount || (uint)listenerHeight >= CameraHeightCount)
            return null;

        // Original member names are ASCII even when the table itself uses CP932.
        // 4F2EF0 selects the row by listener height and the column by speaker height.
        int row = preset * CameraHeightCount + listenerHeight;

        if (OriginalTableFormat.FindRow(table, row, true) is not { } range)
            return null;

        ReadOnlySpan<byte> filename = OriginalTableFormat.Column(table[range].TrimEnd((byte)0), speakerHeight);

        return filename.IsEmpty ? null : Encoding.ASCII.GetString(filename);
    }

    internal static IEnumerable<OriginalLowTalkRow> ReadLowTalk(Func<string, string, byte[]?> readMember)
    {
        foreach (string[] columns in OriginalTableFormat.ReadDialogueRows(readMember(Pack, "LowTalk.lst")))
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

        if (OriginalTableFormat.FindRow(bytes, proposalRow) is not { } range)
            return null;

        string filename = Encoding.ASCII.GetString(bytes.AsSpan(range)).Trim();

        return filename.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? filename : null;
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