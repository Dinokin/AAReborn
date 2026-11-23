namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialStatus
{
    private const int PregnancyHistoryType = 46;
    private const int PregnancyCertainCount = 20;
    private const int PregnancyUnflaggedMinimum = 10;
    private const int PregnancyFlaggedMinimum = 2;

    private sealed record PregnancyCandidate(int PartnerSeat, bool Flagged);

    internal void AdvancePregnancy(bool exempt, Func<int> draw)
    {
        if (exempt || Events(PregnancyHistoryType).Any())
        {
            return;
        }

        var candidates = new List<PregnancyCandidate>();
        for (int partnerSeat = 0; partnerSeat < GameSession.SeatCount; partnerSeat++)
        {
            int riskyInternalFinishCount = EncounterCounter(EncounterCounterKind.RiskyInternalFinishes, partnerSeat);
            bool flagged = EncounterCounter(EncounterCounterKind.OtherRouteFlags, partnerSeat) != 0;
            if (riskyInternalFinishCount >= PregnancyCertainCount)
            {
                candidates.Add(new(partnerSeat, false));
            }
            else if (flagged ? riskyInternalFinishCount >= PregnancyFlaggedMinimum : riskyInternalFinishCount >= PregnancyUnflaggedMinimum)
            {
                candidates.Add(new(partnerSeat, flagged));
            }
        }

        if (candidates.Count != 0)
        {
            int selectedIndex = draw() % candidates.Count;
            var selected = candidates[selectedIndex];
            int pregnancyHistoryValue = selected.Flagged ? 1 : 0;
            RecordEvent(PregnancyHistoryType, pregnancyHistoryValue, selected.PartnerSeat);
        }

        for (int partnerSeat = 0; partnerSeat < GameSession.SeatCount; partnerSeat++)
        {
            SetEncounterCounter(EncounterCounterKind.RiskyInternalFinishes, 0, partnerSeat);
            SetEncounterCounter(EncounterCounterKind.OtherRouteFlags, 0, partnerSeat);
        }
    }
}
