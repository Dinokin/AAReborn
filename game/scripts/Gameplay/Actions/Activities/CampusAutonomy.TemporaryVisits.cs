using AAReborn.Content.Original;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int TemporaryVisitMinimumMilliseconds = 10000;
    private const int TemporaryVisitDelayChoices = 50001;
    private readonly Dictionary<int, int> _specialDoorPartners = [];

    private bool CompleteNpcHomeStudy(Gathering gathering)
    {
        int home = (int)CampusRoom.MaleHome + _class.Roster[gathering.Initiator].Gender;

        if (gathering.VisitReturnPoses is null)
        {
            // 5AD0F0 uses the leader's station exit before a temporary visit.
            if (!NpcPairStationExitReady(gathering, NpcOutingStateFor(gathering), home))
                return false;

            _npcOutings.Remove(gathering);
            StartTemporaryVisit(gathering, home);

            return false;
        }

        if (Clock < gathering.VisitUntil)
            return false;

        RestoreTemporaryVisitParticipants(gathering, _world.Routes.DoorExitAnchor((int)CampusRoom.Station, home, StationTransferVariant));

        return true;
    }

    private void StartTemporaryVisit(Gathering gathering, int destination)
    {
        gathering.VisitReturnPoses = gathering.Seats.Select(TransferParticipant).ToArray();
        gathering.VisitUntil = Clock + (TemporaryVisitMinimumMilliseconds + _draw() % TemporaryVisitDelayChoices) / CampusMillisecondsPerSecond;

        TemporaryVisitPose TransferParticipant(int seat) => new(seat, TransferNpcPairOutingSeat(seat, destination));
    }

    private void RestoreTemporaryVisitParticipants(Gathering gathering, Transform3D? anchor = null)
    {
        if (gathering.VisitReturnPoses is not { } returnPoses)
            return;

        foreach ((int seat, Transform3D pose) in returnPoses)
        {
            if (_class.Roster.ContainsKey(seat))
                _world.Move(seat, gathering.DestinationRoom, anchor ?? pose);
        }

        gathering.VisitReturnPoses = null;
    }

    private bool CompleteNpcSpecialDoor(Gathering gathering)
    {
        var privateRoom = (int)CampusRoomRules.PrivateRoom((CampusRoom)gathering.DestinationRoom);

        if (gathering.VisitReturnPoses is null)
        {
            StartTemporaryVisit(gathering, privateRoom);

            return false;
        }

        if (Clock < gathering.VisitUntil)
            return false;

        // 5AD0F0 places both actors at the public room's exit anchor before offscreen resolution.
        RestoreTemporaryVisitParticipants(gathering, _world.Routes.DoorExitAnchor(gathering.DestinationRoom, privateRoom, 0));
        int recipient = gathering.Invitees[0];
        var request = new CampusEncounterRequest(gathering.ActionId, gathering.Initiator, recipient, gathering.DestinationRoom, CampusEncounterRoute.Invitation);
        _social.SimulateEncounterSession(request, _class.CycleDay, OriginalEncounterCatalog.LoadStyles(_callbacks.ReadMember), _draw);
        ClearSpecialDoorPartner(gathering.Initiator);
        ClearSpecialDoorPartner(recipient);
        _specialDoorPartners[gathering.Initiator] = recipient;
        _specialDoorPartners[recipient] = gathering.Initiator;

        return true;
    }

    private void ClearSpecialDoorPartner(int seat)
    {
        if (_specialDoorPartners.Remove(seat, out int partner))
            _specialDoorPartners.Remove(partner);
    }

    internal sealed record TemporaryVisitPose(int Seat, Transform3D Pose);
}