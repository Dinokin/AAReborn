using Godot;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    internal int SimulationActionId
    {
        get
        {
            return _encounterInterruption is not null || _interruptedEncounter is not null ? _actionId :
                _manualIntervention?.ActionId ?? (_publicSlap || _incoming || IsPromisedDate ? _actionId : _outcome?.Action ?? (int)CampusAction.None);
        }
    }

    internal int? SimulationOther
    {
        get
        {
            return _interruptedPartner;
        }
    }

    internal IEnumerable<int> SimulationParticipants
    {
        get
        {
            yield return _partner;
            if (_manualIntervention is { } intervention)
            {
                if (intervention.ActionId == (int)CampusAction.ContestConversation)
                    yield return intervention.Observer;
                else
                    yield return intervention.Selected == _details.PlayerSeat ? intervention.OtherSeat : intervention.Selected;

                yield break;
            }

            if (_interruptedPartner is { } interruptedPartnerSeat)
            {
                yield return interruptedPartnerSeat;
            }
        }
    }
}
