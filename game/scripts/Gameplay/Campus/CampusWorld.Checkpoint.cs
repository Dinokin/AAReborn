using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusWorld
{
    internal CampusWorldCheckpoint CaptureCheckpoint() => new(SchoolDay.CaptureCheckpoint(), PlayerTravel.CaptureCheckpoint(), new Dictionary<int, CampusActorMotion>(_motions), new Dictionary<int, CampusRoomPointReservation>(_roomPoints))
    {
        PlayerLocation = PlayerLocation,
        RosterOrder = details.Roster.Keys.ToArray(),
        Locations = new Dictionary<int, CampusActorLocation>(_locations),
        PreservedPlayerPosition = _preservedPlayerPosition,
        // Simultaneous arrivals consume random draws in timer order, independent of placement order.
        PendingArrivals = new Dictionary<int, double>(_morningArrivals),
        ArrivalPlayerRoom = _arrivalPlayerRoom,
        SundayReturnees = new Dictionary<int, int>(_sundayReturnees),
        PairedGesture = CapturePairedGesture()
    };

    internal void RestoreCheckpoint(CampusWorldCheckpoint checkpoint, CampusSocialState social)
    {
        _scheduledRoomChanges = null;
        PlayerLocation = checkpoint.PlayerLocation;
        _locations.Clear();

        foreach ((int seat, CampusActorLocation location) in checkpoint.Locations)
            _locations.Add(seat, location);

        SchoolDay.RestoreCheckpoint(checkpoint.SchoolDay);
        PlayerTravel.RestoreCheckpoint(checkpoint.PlayerTravel);

        _motions.Clear();

        foreach ((int seat, CampusActorMotion motion) in checkpoint.Motions)
            _motions.Add(seat, motion);

        _roomPoints.Clear();

        foreach ((int seat, CampusRoomPointReservation reservation) in checkpoint.RoomPoints)
            _roomPoints.Add(seat, reservation);

        _preservedPlayerPosition = checkpoint.PreservedPlayerPosition;
        _morningArrivals.Clear();

        foreach ((int seat, double arrival) in checkpoint.PendingArrivals)
            _morningArrivals.Add(seat, arrival);

        _arrivalSocial = social;
        _arrivalDraw = CampusRandom.Draw;
        _arrivalPlayerRoom = checkpoint.ArrivalPlayerRoom;
        _sundayReturnees.Clear();

        foreach ((int seat, int anchor) in checkpoint.SundayReturnees)
        {
            if (details.Roster.ContainsKey(seat))
                _sundayReturnees.Add(seat, anchor);
        }

        RestorePairedGestureCheckpoint(checkpoint.PairedGesture);
    }
}