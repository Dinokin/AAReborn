using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private bool StartPlayerGroupEncounterApproach(CampusEncounterRequest request)
    {
        if (_simulation.BeginGroupApproach(request, StopWalking) is not { } target)
            return false;

        ShowTarget(request.RecipientSeat);
        ApproachClassmate(target);

        return _simulation.GroupEncounterApproach is null || Travel.PursuitSeat == request.RecipientSeat;
    }

    private bool CompletePlayerGroupEncounterApproach(int partner)
    {
        if (!_simulation.CompleteGroupApproach(partner))
            return false;

        RefreshHud();

        return true;
    }

    private void CancelPlayerGroupEncounterApproach(CampusEncounterRequest request)
    {
        if (!_simulation.CancelGroupApproach(request))
            return;

        StopWalking();
        RefreshHud();
    }
}