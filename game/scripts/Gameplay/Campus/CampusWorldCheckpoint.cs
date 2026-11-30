using Godot;
using AAReborn.Characters.Appearance;

namespace AAReborn.Gameplay.Campus;

internal sealed record CampusWorldCheckpoint(
    CampusSchoolDayCheckpoint SchoolDay,
    CampusPlayerTravelCheckpoint PlayerTravel,
    IReadOnlyDictionary<int, CampusActorMotion> Motions,
    IReadOnlyDictionary<int, CampusRoomPointReservation> RoomPoints)
{
    internal required CampusActorLocation PlayerLocation { get; init; }
    internal required int[] RosterOrder { get; init; }
    internal required IReadOnlyDictionary<int, CampusActorLocation> Locations { get; init; }
    internal Vector3? PreservedPlayerPosition { get; init; }
    internal required IReadOnlyDictionary<int, double> PendingArrivals { get; init; }
    internal required int ArrivalPlayerRoom { get; init; }
    internal required IReadOnlyDictionary<int, int> SundayReturnees { get; init; }
    internal CampusPairedGestureCheckpoint? PairedGesture { get; init; }
}

internal readonly record struct CampusRoomPointReservation(int Room, string Anchor);

internal sealed record CampusPairedGestureCheckpoint(CampusPairedActorCheckpoint Player, CampusPairedActorCheckpoint Partner);

internal sealed record CampusPairedActorCheckpoint(int Seat, CampusActorLocation Origin, bool MatchesRoster);

internal sealed record CampusSchoolDayCheckpoint(CampusPeriod Period, IReadOnlyDictionary<int, CampusStudentCheckpoint> Students);

internal sealed record CampusStudentCheckpoint(WardrobeSlot Outfit, ClothingPreviewState Clothing, int Room)
{
    internal int? Skirt { get; init; }
    internal bool Ready { get; init; }
    internal bool Bag { get; init; }
    internal bool VisitedClassroom { get; init; }
    internal bool OutingAbsent { get; init; }
}

internal sealed record CampusPlayerTravelCheckpoint(IReadOnlyList<int> Rooms, IReadOnlyList<Vector3> Waypoints, CampusControllerMotion ManualMotion)
{
    internal string? ExitFrame { get; init; }
    internal Vector3? ApproachGoal { get; init; }
    internal double PursuitRefresh { get; init; }
    internal bool Arriving { get; init; }
    internal bool AdvanceRequested { get; init; }
    internal int? PursuitSeat { get; init; }
    internal int? QueuedPursuitSeat { get; init; }
    internal int? ActivityDestination { get; init; }
    internal int? DismissalDestination { get; init; }
    internal bool WalkInsideOnArrival { get; init; }
}
