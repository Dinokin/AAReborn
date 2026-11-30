using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int HomeEncounterAmbienceCategory = 0;
    private const int HomeEncounterGuaranteedScore = 100;
    private const int HomeEncounterHistory = 43;

    internal int NormalizeManualHomeStudy(int action, int response, int score, bool incoming)
    {
        if (response != (int)CampusResponse.Accepted)
            return action;

        bool useHomeEncounterVariant = incoming ? action == (int)CampusAction.StudyAtHomeWithEncounter : score >= HomeEncounterGuaranteedScore;
        useHomeEncounterVariant &= Ambience?.Category == HomeEncounterAmbienceCategory;

        return useHomeEncounterVariant ? (int)CampusAction.StudyAtHomeWithEncounter : (int)CampusAction.StudyAtHome;
    }

    internal void RegisterManualHomeEncounter(CampusSocialOutcome outcome)
    {
        int partner = outcome.InitiatorSeat == _playerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        ConsumeEarnedManualEncounterAgreements(partner);
        if (outcome.Action == (int)CampusAction.StudyAtHomeWithEncounter)
        {
            _actors[_playerSeat].Status.RecordEvent(
                HomeEncounterHistory,
                0,
                _playerSeat,
                partner);
            _actors[partner].Status.RecordEvent(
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
