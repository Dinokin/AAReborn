using Godot;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    internal int SimulationActionId
    {
        get
        {
            return _encounterInterruption is not null || _session.InterruptedEncounter is not null ? _session.Action :
                _session.ManualIntervention?.ActionId ?? (_publicSlap || _session.Incoming || IsPromisedDate ? _session.Action : _session.Outcome?.Action ?? (int)CampusAction.None);
        }
    }

    internal int? SimulationOther
    {
        get
        {
            return _session.InterruptedPartner;
        }
    }

    internal IEnumerable<int> SimulationParticipants
    {
        get
        {
            yield return _session.Partner;
            if (_session.ManualIntervention is { } intervention)
            {
                if (intervention.ActionId == (int)CampusAction.ContestConversation)
                    yield return intervention.Observer;
                else
                    yield return intervention.Selected == _details.PlayerSeat ? intervention.OtherSeat : intervention.Selected;

                yield break;
            }

            if (_session.InterruptedPartner is { } interruptedPartnerSeat)
            {
                yield return interruptedPartnerSeat;
            }
        }
    }
}
