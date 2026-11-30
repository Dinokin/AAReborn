using System.Text.RegularExpressions;

namespace AAReborn.Gameplay.Campus;

// Confirmed 2DMap and activity-controller IDs.
internal enum CampusRoom
{
    MaleLockerRoom = 4,
    FemaleLockerRoom = 5,
    MaleShower = 6,
    FemaleShower = 7,
    StaffRoom = 16,
    Library = 18,
    Classroom = 19,
    MaleRestroom = 20,
    FemaleRestroom = 21,
    Station = 39,
    MainGate = 0,
    BackStreet = 1,
    GymnasiumFront = 2,
    CampusRoute = 3,
    BuildingEntrance = 8,
    StaffRoomFront = 9,
    RestroomFront = 10,
    ClassroomFront = 11,
    RooftopStairs = 12,
    OldBuildingFirstFloor = 13,
    OldBuildingSecondFloor = 14,
    OldBuildingThirdFloor = 15,
    Infirmary = 17,
    Rooftop = 22,
    GuidanceRoomFront = 23,
    CafeteriaFront = 24,
    Courtyard = 25,
    SecondFloorWalkway = 26,
    ThirdFloorWalkway = 27,
    Pool = 28,
    AthleticField = 29,
    BallSportsFacility = 30,
    MartialArtsHall = 31,
    Gymnasium = 32,
    ArtRoom = 33,
    MultipurposeRoom = 34,
    JapaneseStyleRoom = 35,
    MartialArtsHallBack = 36,
    MartialArtsHallFront = 37,
    Cafeteria = 38,
    MaleHome = 43,
    FemaleHome = 44,
    MaleShowerPrivateRoom = 45,
    FemaleShowerPrivateRoom = 46,
    MaleRestroomPrivateRoom = 47,
    FemaleRestroomPrivateRoom = 48,
    GuidanceRoomPrivateRoom = 49,
    GymnasiumPrivateRoom = 50,
    StationPrivateRoom = 51,
    AthleticFieldPrivateRoom = 52,
    Karaoke = 40,
    HaveFunVenue = 41,
    EatingVenue = 42,
}

internal static class CampusRoomNames
{
    internal static string Format(CampusRoom room)
    {
        return Regex.Replace(room.ToString(), "(?<=[a-z])(?=[A-Z])", " ");
    }
}
