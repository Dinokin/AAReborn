using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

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

        bool useHomeEncounterVariant = incoming
            ? outcome.Action == (int)CampusAction.StudyAtHomeWithEncounter
            : outcome.Score >= HomeEncounterGuaranteedScore;
        useHomeEncounterVariant &= AmbienceCategorySource?.Invoke() == HomeEncounterAmbienceCategory;
        int homeStudyActionId = useHomeEncounterVariant ? (int)CampusAction.StudyAtHomeWithEncounter : (int)CampusAction.StudyAtHome;

        return outcome with
        {
            Action = homeStudyActionId
        };
    }

    internal void RegisterManualHomeEncounter(CampusSocialOutcome outcome)
    {
        int partner = outcome.InitiatorSeat == _playerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        ConsumeEarnedManualEncounterAgreements(partner);
        if (outcome.Action == (int)CampusAction.StudyAtHomeWithEncounter)
        {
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

    private void ConsumeEarnedManualEncounterAgreements(int partner)
    {
        var player = _actors[_playerSeat];
        if (player.Status.EncounterAgreement(0, partner) is > 0)
        {
            player.Status.ConsumeEncounterAgreements(partner);
            _actors[partner].Status.ConsumeEncounterAgreements(_playerSeat);
        }
    }

    internal void RecordSkipClass(int initiator, int recipient, CampusPeriod period)
    {
        int[] seats = [initiator, recipient];
        RecordOutingAbsence(_actors[initiator], period, seats);
        RecordOutingAbsence(_actors[recipient], period, seats);
    }
}
