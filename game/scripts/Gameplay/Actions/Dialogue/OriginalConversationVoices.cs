using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Gameplay.Actions.Dialogue;

internal static class OriginalConversationVoices
{
    private const string VoiceCueFile = "jg2_05_00_000.lst";

    internal static string? ReadPublicVoiceFile(int row, Func<string, string, byte[]?> readMember)
    {
        string? file = OriginalTableFormat.ReadLines(readMember(OriginalTableFiles.Play, VoiceCueFile)).Skip(row).FirstOrDefault()?.TrimEnd('\0');

        return file?.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) == true ? file : null;
    }

    internal static string? ReadEncounterProposalFile(Func<string, string, byte[]?> readMember)
    {
        const int proposalRow = 8;

        if (readMember(OriginalTableFiles.Play, VoiceCueFile) is not { } bytes)
            return null;

        if (OriginalTableFormat.FindRow(bytes, proposalRow) is not { } range)
            return null;

        string filename = Encoding.ASCII.GetString(bytes.AsSpan(range)).Trim();

        return filename.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? filename : null;
    }
}