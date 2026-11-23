using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Class;

namespace AAReborn.Content.Original;

internal static class OriginalEncounterCounterIds
{
    private const int FirstCounterOffset = 0x334;
    private const int FirstScalarOffset = 0x1f0;

    internal static EncounterCounterProgress FromOffset(int offset, int count)
    {
        if (offset < FirstCounterOffset)
        {
            var kind = EncounterCounterKind.IntelligenceAssessment + ((offset - FirstScalarOffset) / sizeof(int));

            return new(kind, null, count);
        }

        int index = (offset - FirstCounterOffset) / sizeof(int);

        return new((EncounterCounterKind)(index / ClassSaveFile.Seats), index % ClassSaveFile.Seats, count);
    }

    internal static int ToOffset(EncounterCounterProgress counter)
    {
        return counter.CounterpartSeat is { } seat
            ? PairOffset(counter.Kind, seat)
            : ScalarOffset(counter.Kind);
    }

    internal static int ScalarOffset(EncounterCounterKind kind)
    {
        return FirstScalarOffset + (kind - EncounterCounterKind.IntelligenceAssessment) * sizeof(int);
    }

    internal static int PairOffset(EncounterCounterKind kind, int seat)
    {
        return FirstCounterOffset + ((int)kind * ClassSaveFile.Seats + seat) * sizeof(int);
    }
}
