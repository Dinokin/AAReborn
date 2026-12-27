using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Rendering.Characters.Shared;

internal static class OriginalBodyFrames
{
    internal const string MaleTable = "jg2p_00_00_00_00.lst";
    internal const string FemaleTable = "jg2p_00_01_00_00.lst";

    internal static string[]? FocusFrames(int gender)
    {
        const int focusPointCount = 3;
        string table = gender == 0 ? MaleTable : FemaleTable;
        byte[]? focusTableBytes = Assets.Instance.ReadMember(OriginalTableFiles.Maker, table);

        if (focusTableBytes is null)
            return null;

        ReadOnlySpan<char> text = OriginalTableFormat.DecodeShiftJis(focusTableBytes).AsSpan();

        foreach (Range range in text.Split('\n'))
        {
            ReadOnlySpan<char> line = text[range].TrimStart();

            if (line.Length < 2 || line[0] != '0' || !char.IsWhiteSpace(line[1]))
                continue;

            string[] frames = line[1..].ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

            if (frames.Length >= focusPointCount)
                return frames;
        }

        return null;
    }
}