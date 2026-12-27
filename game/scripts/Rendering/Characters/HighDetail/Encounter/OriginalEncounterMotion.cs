using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal enum EncounterMotionSection
{
    Intro,
    Action,
    Climax,
    Splash
}

internal static class OriginalEncounterMotion
{
    private const int MaximumMotionSlots = 64;
    private const int MotionSlotColumn = 1;
    private const int FilenameMinimumColumns = 3;
    private const int IntroMinimumColumns = 20;
    private const int FirstIntroPersonalityColumn = 6;

    private static readonly Lock TableGate = new();
    private static readonly Dictionary<EncounterMotionSection, int[]> MotionSections = [];
    private static byte[]? _motionSource;

    private static string SectionName(EncounterMotionSection section)
    {
        return section switch
        {
            EncounterMotionSection.Intro => "【導入】",
            EncounterMotionSection.Action => "【行為】",
            EncounterMotionSection.Climax => "【絶頂】",
            EncounterMotionSection.Splash => "【ブッカケ】",
            _ => throw new ArgumentOutOfRangeException(nameof(section))
        };
    }

    internal static int[] LoadMotionSlots(EncounterMotionSection section, Func<string, string, byte[]?> readMember)
    {
        OriginalEncounterTables.TableSource table = OriginalEncounterTables.ReadSource("H_Motion.lst", readMember);
        byte[] source = table.Bytes;

        lock (TableGate)
        {
            if (!ReferenceEquals(source, _motionSource) && (_motionSource is null || !source.AsSpan().SequenceEqual(_motionSource)))
            {
                _motionSource = table.Shared ? source : (byte[])source.Clone();
                MotionSections.Clear();
            }

            if (!MotionSections.TryGetValue(section, out int[]? slots))
            {
                slots = ParseMotionSlots(SectionName(section), source);
                MotionSections.Add(section, slots);
            }

            return (int[])slots.Clone();
        }
    }

    private static int[] ParseMotionSlots(string section, byte[] source)
    {
        using IEnumerator<string[]> rows = OriginalTableFormat.ReadEncounterRows(source).GetEnumerator();

        while (rows.MoveNext())
        {
            if (rows.Current is not [var name, var countText, ..] || name != section)
                continue;

            if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out int clipSlotCount) || clipSlotCount is < 1 or > MaximumMotionSlots)
                break;

            var slots = new int[clipSlotCount];

            for (var slotIndex = 0; slotIndex < slots.Length; slotIndex++)
            {
                if (!rows.MoveNext() || rows.Current.Length <= MotionSlotColumn || !int.TryParse(rows.Current[MotionSlotColumn], NumberStyles.Integer, CultureInfo.InvariantCulture, out slots[slotIndex]) || !XaAnimation.IsClipIndex(slots[slotIndex]))
                {
                    var invalidSlotsMessage = $"The original encounter motion section '{section}' has invalid slots.";

                    throw new InvalidDataException(invalidSlotsMessage);
                }
            }

            return slots;
        }

        var missingSectionMessage = $"The original encounter motion section '{section}' is missing.";

        throw new InvalidDataException(missingSectionMessage);
    }

    internal static MotionFilename ReadFilename(EncounterMotionSection motion)
    {
        string section = SectionName(motion);

        foreach (string[] filenameColumns in OriginalEncounterTables.ReadRows("H_FileName.lst", Assets.Instance.ReadMember))
        {
            if (filenameColumns.Length >= FilenameMinimumColumns && filenameColumns[0] == section && filenameColumns[1].Length > 0 && int.TryParse(filenameColumns[2], out int mask))
                return new MotionFilename(filenameColumns[1], mask);
        }

        var missingFilenameMessage = $"The original encounter filename '{section}' is missing.";

        throw new InvalidDataException(missingFilenameMessage);
    }

    internal static IEnumerable<IntroOption> Intros(int personalityGroup, IntroContext context)
    {
        foreach (string[] introColumns in OriginalEncounterTables.ReadRows("H_Intro.lst", Assets.Instance.ReadMember))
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