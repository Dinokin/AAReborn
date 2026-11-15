internal sealed partial class CampusSocialStatus
{
    private const int PregnancyHistoryType = 46;
    private const int PregnancyRiskCountOffset = 0x780;
    private const int PregnancyRiskFlagOffset = 0x7e4;
    private const int PregnancyCertainCount = 20;
    private const int PregnancyUnflaggedMinimum = 10;
    private const int PregnancyFlaggedMinimum = 2;

    private sealed record PregnancyCandidate(int Seat, bool Flagged);

    internal void AdvancePregnancy(bool exempt, Func<int> draw)
    {
        if (exempt || Events(PregnancyHistoryType).Any())
        {
            return;
        }

        var candidates = new List<PregnancyCandidate>();
        for (int seat = 0; seat < ClassSaves.SeatCount; seat++)
        {
            int partnerOffset = seat * sizeof(int);
            int countOffset = PregnancyRiskCountOffset + partnerOffset;
            int flagOffset = PregnancyRiskFlagOffset + partnerOffset;
            int count = EncounterWord(countOffset);
            bool flagged = EncounterWord(flagOffset) != 0;
            if (count >= PregnancyCertainCount)
            {
                candidates.Add(new(seat, false));
            }
            else if (flagged ? count >= PregnancyFlaggedMinimum : count >= PregnancyUnflaggedMinimum)
            {
                candidates.Add(new(seat, flagged));
            }
        }

        if (candidates.Count != 0)
        {
            int selectedIndex = draw() % candidates.Count;
            var selected = candidates[selectedIndex];
            int value = selected.Flagged ? 1 : 0;
            RecordEvent(PregnancyHistoryType, value, selected.Seat);
        }

        for (int seat = 0; seat < ClassSaves.SeatCount; seat++)
        {
            int partnerOffset = seat * sizeof(int);
            int countOffset = PregnancyRiskCountOffset + partnerOffset;
            int flagOffset = PregnancyRiskFlagOffset + partnerOffset;
            SetEncounterWord(countOffset, 0);
            SetEncounterWord(flagOffset, 0);
        }
    }
}
