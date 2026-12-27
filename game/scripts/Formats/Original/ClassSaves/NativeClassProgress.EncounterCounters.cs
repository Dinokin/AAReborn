using System.Buffers.Binary;
using AAReborn.Gameplay.Class;
using static AAReborn.Formats.Original.ClassSaves.NativeStatusLayout;

namespace AAReborn.Formats.Original.ClassSaves;

internal static partial class NativeClassProgress
{
    private const int FirstAssessmentOffset = 0x1f0;
    private const int FirstEncounterTotalOffset = 0x204;
    private const int FirstPairCounterOffset = 0x334;

    private static EncounterCounterProgress[] ReadEncounterCounters(ReadOnlySpan<byte> fixedFields)
    {
        var counters = new List<EncounterCounterProgress>();

        for (int offset = FirstAssessmentOffset; offset < PartnerNamesOffset; offset += sizeof(int))
        {
            int count = BinaryPrimitives.ReadInt32LittleEndian(fixedFields[(offset - FixedStartOffset)..]);
            int initial = offset < FirstEncounterTotalOffset ? -1 : 0;

            if (count != initial)
                counters.Add(ReadEncounterCounter(offset, count));
        }

        for (int offset = FirstPairCounterOffset; offset < FixedEndOffset; offset += sizeof(int))
        {
            int count = BinaryPrimitives.ReadInt32LittleEndian(fixedFields[(offset - FixedStartOffset)..]);

            if (count != 0)
                counters.Add(ReadEncounterCounter(offset, count));
        }

        return counters.ToArray();
    }

    private static EncounterCounterProgress ReadEncounterCounter(int offset, int count)
    {
        if (offset < FirstPairCounterOffset)
        {
            EncounterCounterKind kind = EncounterCounterKind.IntelligenceAssessment + (offset - FirstAssessmentOffset) / sizeof(int);

            return new EncounterCounterProgress(kind, null, count);
        }

        int index = (offset - FirstPairCounterOffset) / sizeof(int);

        return new EncounterCounterProgress((EncounterCounterKind)(index / ClassSaveFile.Seats), index % ClassSaveFile.Seats, count);
    }

    private static int EncounterCounterOffset(EncounterCounterProgress counter) => counter.CounterpartSeat is { } seat ? PairOffset(counter.Kind, seat) : ScalarOffset(counter.Kind);

    private static int ScalarOffset(EncounterCounterKind kind) => FirstAssessmentOffset + (kind - EncounterCounterKind.IntelligenceAssessment) * sizeof(int);

    private static int PairOffset(EncounterCounterKind kind, int seat) => FirstPairCounterOffset + ((int)kind * ClassSaveFile.Seats + seat) * sizeof(int);
}