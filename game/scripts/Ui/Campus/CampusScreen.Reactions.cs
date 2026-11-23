using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private bool HandleIncomingReaction(CampusSocialOutcome outcome)
    {
        if (!CampusPlayerTravel.HandlesDismissal(outcome, _details.PlayerSeat))
            return false;

        if (Travel.DismissalRoom(outcome, _currentRoom) is { } destination)
        {
            _autonomy?.TakeManualPlayerControl();
            if (Travel.StartDismissal(destination, QueueRoomRoute))
            {
                RefreshSimulationReservations();
                RefreshHud();
            }
        }

        return true;
    }

    private void FinishDismissal()
    {
        if (_world?.PlayerTravel.FinishDismissal() != true)
            return;

        RefreshSimulationReservations();
        RefreshHud();
    }
}
