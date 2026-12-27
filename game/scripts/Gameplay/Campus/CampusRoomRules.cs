namespace AAReborn.Gameplay.Campus;

internal static class CampusRoomRules
{
    internal static bool IsOutdoor(int room) => (CampusRoom)room is CampusRoom.MainGate or CampusRoom.BackStreet or CampusRoom.GymnasiumFront or CampusRoom.CampusRoute or CampusRoom.Rooftop or CampusRoom.CafeteriaFront or CampusRoom.Courtyard or CampusRoom.ThirdFloorWalkway or CampusRoom.Pool or CampusRoom.AthleticField or CampusRoom.BallSportsFacility or CampusRoom.MartialArtsHallBack or CampusRoom.MartialArtsHallFront or CampusRoom.Station;

    internal static bool IsSpecialDoor(int destination) => destination is >= (int)CampusRoom.MaleShowerPrivateRoom and <= (int)CampusRoom.AthleticFieldPrivateRoom;

    internal static bool WrongGenderRoom(int roomId, int gender)
    {
        if (gender == 1)
            return roomId is (int)CampusRoom.MaleLockerRoom or (int)CampusRoom.MaleShower or (int)CampusRoom.MaleRestroom or (int)CampusRoom.MaleShowerPrivateRoom or (int)CampusRoom.MaleRestroomPrivateRoom;

        return roomId is (int)CampusRoom.FemaleLockerRoom or (int)CampusRoom.FemaleShower or (int)CampusRoom.FemaleRestroom or (int)CampusRoom.FemaleShowerPrivateRoom or (int)CampusRoom.FemaleRestroomPrivateRoom;
    }

    internal static CampusRoom StagingRoom(CampusRoom room, int initiator, int gender)
    {
        // 5A0AF0 chooses a public staging room from the initiator's contact room.
        if (initiator == GameSession.TeacherSeat)
            return room is CampusRoom.CampusRoute or CampusRoom.Station ? CampusRoom.Station : CampusRoom.GuidanceRoomFront;

        return room switch
        {
            CampusRoom.BackStreet or CampusRoom.CafeteriaFront or CampusRoom.AthleticField or CampusRoom.BallSportsFacility or CampusRoom.Cafeteria => CampusRoom.AthleticField,
            CampusRoom.GymnasiumFront or CampusRoom.Pool or CampusRoom.MartialArtsHall or CampusRoom.Gymnasium or CampusRoom.MartialArtsHallBack or CampusRoom.MartialArtsHallFront => CampusRoom.Gymnasium,
            CampusRoom.CampusRoute or CampusRoom.Station => CampusRoom.Station,
            CampusRoom.MaleLockerRoom or CampusRoom.MaleShower => CampusRoom.MaleShower,
            CampusRoom.FemaleLockerRoom or CampusRoom.FemaleShower => CampusRoom.FemaleShower,
            CampusRoom.OldBuildingFirstFloor or CampusRoom.OldBuildingSecondFloor or CampusRoom.OldBuildingThirdFloor or CampusRoom.Courtyard or CampusRoom.ThirdFloorWalkway or CampusRoom.ArtRoom or CampusRoom.MultipurposeRoom or CampusRoom.JapaneseStyleRoom => gender == 0 ? CampusRoom.MaleShower : CampusRoom.FemaleShower,
            CampusRoom.MaleRestroom or CampusRoom.FemaleRestroom => room,
            _ => gender == 0 ? CampusRoom.MaleRestroom : CampusRoom.FemaleRestroom
        };
    }

    internal static CampusRoom PrivateRoom(CampusRoom stagingRoom)
    {
        return stagingRoom switch
        {
            CampusRoom.MaleShower => CampusRoom.MaleShowerPrivateRoom,
            CampusRoom.FemaleShower => CampusRoom.FemaleShowerPrivateRoom,
            CampusRoom.MaleRestroom => CampusRoom.MaleRestroomPrivateRoom,
            CampusRoom.FemaleRestroom => CampusRoom.FemaleRestroomPrivateRoom,
            CampusRoom.GuidanceRoomFront => CampusRoom.GuidanceRoomPrivateRoom,
            CampusRoom.Gymnasium => CampusRoom.GymnasiumPrivateRoom,
            CampusRoom.Station => CampusRoom.StationPrivateRoom,
            CampusRoom.AthleticField => CampusRoom.AthleticFieldPrivateRoom,
            _ => CampusRoom.Station
        };
    }

    internal static CampusRoom PublicRoom(CampusRoom privateRoom)
    {
        // 5A0A90 looks up the public room by the private room ID.
        return privateRoom switch
        {
            CampusRoom.MaleShowerPrivateRoom => CampusRoom.MaleShower,
            CampusRoom.FemaleShowerPrivateRoom => CampusRoom.FemaleShower,
            CampusRoom.MaleRestroomPrivateRoom => CampusRoom.MaleRestroom,
            CampusRoom.FemaleRestroomPrivateRoom => CampusRoom.FemaleRestroom,
            CampusRoom.GuidanceRoomPrivateRoom => CampusRoom.GuidanceRoomFront,
            CampusRoom.GymnasiumPrivateRoom => CampusRoom.Gymnasium,
            CampusRoom.StationPrivateRoom => CampusRoom.Station,
            CampusRoom.AthleticFieldPrivateRoom => CampusRoom.AthleticField,
            _ => throw new ArgumentOutOfRangeException(nameof(privateRoom))
        };
    }
}