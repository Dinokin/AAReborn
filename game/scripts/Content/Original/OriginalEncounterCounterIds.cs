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

        return new((EncounterCounterKind)(index / GameSession.SeatCount), index % GameSession.SeatCount, count);
    }

    internal static int ToOffset(EncounterCounterProgress counter)
    {
        return counter.CounterpartSeat is { } seat
            ? FirstCounterOffset + ((int)counter.Kind * GameSession.SeatCount + seat) * sizeof(int)
            : FirstScalarOffset + (counter.Kind - EncounterCounterKind.IntelligenceAssessment) * sizeof(int);
    }
}
