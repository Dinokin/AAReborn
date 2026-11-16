internal sealed partial class CampusSocialState
{
    private const int HomeEncounterAmbienceCategory = 0;
    private const int HomeEncounterGuaranteedScore = 100;
    private const int NoHomeStudyEffectRow = -1;
    private const int HomeEncounterHistory = 43;

    internal CampusSocialOutcome NormalizeManualHomeStudy(CampusSocialOutcome outcome, bool incoming)
    {
        if (outcome.Response != (int)CampusResponse.Accepted)
        {
            return outcome;
        }

        bool encounter = incoming
            ? outcome.Action == (int)CampusAction.StudyAtHomeWithEncounter
            : outcome.Score >= HomeEncounterGuaranteedScore;
        encounter &= AmbienceCategorySource?.Invoke() == HomeEncounterAmbienceCategory;
        int action = encounter ? (int)CampusAction.StudyAtHomeWithEncounter : (int)CampusAction.StudyAtHome;

        return outcome with
        {
            Action = action
        };
    }

    internal void RegisterManualHomeEncounter(CampusSocialOutcome outcome)
    {
        if (outcome.Action == (int)CampusAction.StudyAtHomeWithEncounter)
        {
            int partner = outcome.InitiatorSeat == _playerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
            _actors[_playerSeat].RecordEvent(
                HomeEncounterHistory,
                0,
                _playerSeat,
                partner);
            _actors[partner].RecordEvent(
                HomeEncounterHistory,
                0,
                _playerSeat,
                partner);
        }
        _pendingEncounters.Add(outcome);
    }

    internal void RecordSkipClass(int initiator, int recipient, CampusPeriod period)
    {
        int[] seats = [initiator, recipient];
        RecordOutingAbsence(_actors[initiator], period, seats);
        RecordOutingAbsence(_actors[recipient], period, seats);
    }
}
