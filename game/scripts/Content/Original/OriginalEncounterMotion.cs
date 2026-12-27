using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Content.Original;

internal static class OriginalEncounterMotion
{
    private const int TableCodePage = 932;
    private const int FilenameMinimumColumns = 3;
    private const int IntroMinimumColumns = 20;
    private const int FirstIntroPersonalityColumn = 6;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!;

    internal static MotionFilename ReadFilename(string section)
    {
        foreach (string[] filenameColumns in OriginalEncounterCatalog.ReadRows("H_FileName.lst", Assets.Instance.ReadMember))
        {
            if (filenameColumns.Length >= FilenameMinimumColumns && filenameColumns[0] == section && filenameColumns[1].Length > 0 && int.TryParse(filenameColumns[2], out int mask))
                return new MotionFilename(filenameColumns[1], mask);
        }

        var missingFilenameMessage = $"The original encounter filename '{section}' is missing.";

        throw new InvalidDataException(missingFilenameMessage);
    }

    internal static string[]? FocusFrames(int gender)
    {
        const int focusPointCount = 3;
        string table = gender == 0 ? "jg2p_00_00_00_00.lst" : "jg2p_00_01_00_00.lst";
        byte[]? focusTableBytes = Assets.Instance.ReadMember("jg2e00_00_00", table);

        if (focusTableBytes is null)
            return null;

        ReadOnlySpan<char> text = ShiftJis.GetString(focusTableBytes).AsSpan();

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

    internal static IEnumerable<IntroOption> Intros(int personalityGroup, IntroContext context)
    {
        foreach (string[] introColumns in OriginalEncounterCatalog.ReadRows("H_Intro.lst", Assets.Instance.ReadMember))
        {
            // 0x48DEE0 checks the recipient's motion group, force/interest flags and initiating gender.
            // Scene flags at +0x50/+0x60 and extra saved character conditions remain unset here.
            if (introColumns.Length < IntroMinimumColumns ||
                introColumns[2] is not ("着" or "半") ||
                introColumns[FirstIntroPersonalityColumn + personalityGroup] == "0" ||
                !Matches(introColumns[11], context.Forced) ||
                (introColumns[12] != "-" && introColumns[12] != (context.InitiatorGender == 0 ? "男" : "女")) ||
                !Matches(introColumns[13], context.Rut) ||
                !Matches(introColumns[14], false) ||
                introColumns[15] != "-" ||
                !Matches(introColumns[16], context.FemalePair) ||
                introColumns[17] != "-" ||
                introColumns[18] != "-" ||
                !int.TryParse(introColumns[19], out int priority) ||
                !int.TryParse(introColumns[0], out int slot) ||
                !XaAnimation.IsClipIndex(slot))
                continue;

            yield return new IntroOption(slot, priority, introColumns[2] == "半", introColumns[3] == "1");
        }
    }

    private static bool Matches(string field, bool condition) => field == "-" || field == (condition ? "1" : "0");

    internal readonly record struct MotionFilename(string Stem, int HeightRoleMask);

    internal sealed record IntroContext(int InitiatorGender, bool Forced, bool Rut, bool FemalePair);
    internal sealed record IntroOption(int Slot, int Priority, bool HalfDress, bool LiftSkirt);
}