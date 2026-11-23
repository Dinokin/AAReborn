using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private CampusEncounterRequest? _playerGroupEncounterApproach;

    private bool StartPlayerGroupEncounterApproach(CampusEncounterRequest request)
    {
        if (_world.Location(request.RecipientSeat) is not { } recipientLocation || recipientLocation.Room != _currentRoom)
        {
            return false;
        }

        StopWalking();
        _playerGroupEncounterApproach = request;
        _playerActivity = true;
        _pursuitTargetSeat = request.RecipientSeat;
        _pursuitRefresh = 0;
        ShowTarget(request.RecipientSeat);
        ApproachClassmate(recipientLocation.Pose.Origin);

        return _playerGroupEncounterApproach is null || _pursuitTargetSeat == request.RecipientSeat;
    }

    private bool CompletePlayerGroupEncounterApproach(int partner)
    {
        if (_playerGroupEncounterApproach is not { } request || request.RecipientSeat != partner)
        {
            return false;
        }

        _playerGroupEncounterApproach = null;
        _playerActivity = false;
        _autonomy?.CompletePlayerGroupEncounterApproach(partner);
        RefreshHud();

        return true;
    }

    private void CancelPlayerGroupEncounterApproach(CampusEncounterRequest request)
    {
        if (_playerGroupEncounterApproach != request)
        {
            return;
        }

        _playerGroupEncounterApproach = null;
        _playerActivity = false;
        StopWalking();
        RefreshHud();
    }
}
