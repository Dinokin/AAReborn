using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private bool _manualTerminalCompleted;

    private void CompleteManualTerminal()
    {
        if (_manualTerminalCompleted)
        {
            return;
        }

        _manualTerminalCompleted = true;
        if (HomeContinuation is { } home)
        {
            _social.RegisterManualHomeEncounter(home);
        }
        else if (_actionId == (int)CampusAction.NeverMind)
        {
            int initiator = _incoming ? _partner : _details.PlayerSeat;
            int recipient = _incoming ? _details.PlayerSeat : _partner;
            _outcome = _social.ResolveManualNeverMindConversation(
                initiator,
                recipient,
                CampusSocialState.Draw,
                RoomId);
        }
        else if (CampusSocialState.IsForcedConversation(_actionId))
        {
            _outcome = _social.ResolveManualForcedConversation(
                _actionId,
                _partner,
                _details.PlayerSeat,
                CampusSocialState.Draw,
                subject: _subject);
            if (_actionId == (int)CampusAction.ForcedBreakUp)
                _aauOrdinaryConversation = _outcome;
        }
        else if (_incoming && _outcome is { Response: (int)CampusResponse.Accepted } outcome)
        {
            if (outcome.Action == (int)CampusAction.RequestKiss)
            {
                _social.RecordManualKiss(outcome.InitiatorSeat, outcome.RecipientSeat);
            }
            else if (outcome.Action == (int)CampusAction.LewdReward)
            {
                _social.ConsumeEncounterAgreements(outcome.InitiatorSeat, outcome.RecipientSeat);
            }
        }
    }
}
