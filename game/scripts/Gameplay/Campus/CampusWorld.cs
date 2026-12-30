using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusActorLocation(int Room, Transform3D Pose);

internal sealed partial class CampusWorld(ClassData details, CampusRoomRoutes routes, Func<int, IReadOnlyList<Transform3D>> spawnAnchors, CampusMovementSources movement)
{
    // Public rooms from the Monday morning capture, with a classroom stop for the test.
    private static readonly int[] InitialPlacementRooms =
    [
        (int)CampusRoom.CampusRoute,
        (int)CampusRoom.BuildingEntrance,
        (int)CampusRoom.ClassroomFront,
        (int)CampusRoom.Classroom,
        (int)CampusRoom.CafeteriaFront,
        (int)CampusRoom.AthleticField
    ];

    private readonly Dictionary<int, IReadOnlyList<Transform3D>> _anchors = [];
    private readonly List<int> _karaokeParty = [];
    private readonly Dictionary<int, CampusActorLocation> _locations = [];
    private readonly Dictionary<int, double> _morningArrivals = [];
    private readonly Dictionary<int, CampusActorMotion> _motions = [];

    private readonly HashSet<string> _occupiedRoomPoints = new(StringComparer.Ordinal);
    private readonly Dictionary<int, CampusRoomPointReservation> _roomPoints = [];
    private Vector3? _preservedPlayerPosition;
    private List<ScheduledRoomChange>? _scheduledRoomChanges;

    internal IReadOnlyDictionary<int, CampusActorLocation> Locations => _locations;
    internal CampusSchoolDay SchoolDay { get; } = new(details);
    internal CampusPlayerTravel PlayerTravel { get; } = new(routes);
    internal CampusRoomRoutes Routes => routes;
    internal bool HasAutoPlayer => _locations.ContainsKey(details.PlayerSeat);

    internal CampusActorLocation PlayerLocation { get; private set; }

    internal event Action<int, CampusActorLocation, bool>? ActorMoved;
    internal event Action<int>? RoomChanged;
    internal event Action<int, bool>? MotionChanged;
    internal event Action? PeriodAppearanceChanged;
    internal event Action? AutoPlayerRemoved;

    internal CampusActorLocation? Location(int seat) => _locations.TryGetValue(seat, out CampusActorLocation location) ? location : null;

    internal static int[] ArrivalRooms(ClassData details)
    {
        return InitialPlacementRooms.Append((int)CampusRoom.StaffRoom).Concat(details.Roster.Keys.Select(seat => CampusSchedule.ClubRoomId(seat, details))).Distinct().ToArray();
    }

    internal void Initialize(CampusActorLocation playerLocation)
    {
        _scheduledRoomChanges = null;
        PlayerLocation = playerLocation;

        foreach (int seat in details.Roster.Keys)
            SchoolDay.InitializeActorState(seat, (int)WardrobeSlot.Uniform, seat == details.PlayerSeat ? playerLocation.Room : -1);

        IEnumerable<Placement> placements = Classmates().Select(InitialPlacement);
        Place(placements, playerLocation.Room, playerLocation.Pose.Origin);

        Placement InitialPlacement(KeyValuePair<int, RosterMember> classmate, int ordinal) => new(classmate.Key, classmate.Key == GameSession.TeacherSeat ? (int)CampusRoom.StaffRoom : InitialPlacementRooms[ordinal % InitialPlacementRooms.Length]);
    }

    internal void SetPlayerPose(Transform3D pose)
    {
        PlayerLocation = PlayerLocation with
        {
            Pose = pose
        };
    }

    internal void FacePlayer(float yaw)
    {
        Basis facing = new Basis(Vector3.Up, yaw).ScaledLocal(PlayerLocation.Pose.Basis.Scale);
        SetPlayerPose(new Transform3D(facing, PlayerLocation.Pose.Origin));
    }

    internal void SetPlayerLocation(CampusActorLocation location)
    {
        PlayerLocation = location;
    }

    internal void EnterPlayerRoom(int room, Transform3D pose, bool deferRoomChange = false)
    {
        int previousRoom = PlayerLocation.Room;
        PlayerLocation = new CampusActorLocation(room, pose);
        int player = details.PlayerSeat;
        SchoolDay.UpdateRoom(player, room);

        if (room == previousRoom)
            return;

        if (deferRoomChange)
            (_scheduledRoomChanges ??= []).Add(new ScheduledRoomChange(player, details.Roster[player].CharacterId, room, true));

        ActorMoved?.Invoke(player, PlayerLocation, true);

        if (!deferRoomChange)
            RoomChanged?.Invoke(player);
    }

    internal void PreservePlayerPositionForPeriod()
    {
        _preservedPlayerPosition = PlayerLocation.Pose.Origin;
    }

    internal void PlacePlayerForPeriod(CampusPeriod period, bool collectRoomChanges)
    {
        SetPeriod(period);
        Place(Classmates().Select(ScheduledPlacement).OfType<Placement>(), PlayerLocation.Room, PlayerLocation.Pose.Origin);

        if (_preservedPlayerPosition is { } preserved)
        {
            SetPlayerPose(new Transform3D(PlayerLocation.Pose.Basis, preserved));
            _preservedPlayerPosition = null;
        }

        Placement? ScheduledPlacement(KeyValuePair<int, RosterMember> classmate)
        {
            if (CampusSchedule.ActivityRoomId(period, details, classmate.Value) is not { } room)
                return null;

            if (collectRoomChanges && _locations.TryGetValue(classmate.Key, out CampusActorLocation previous) && previous.Room != room)
                (_scheduledRoomChanges ??= []).Add(new ScheduledRoomChange(classmate.Key, classmate.Value.CharacterId, room));

            return new Placement(classmate.Key, room);
        }
    }

    internal void PublishScheduledRoomChanges(Func<int, RosterMember?> currentMember)
    {
        if (_scheduledRoomChanges is not { } roomChanges)
            return;

        _scheduledRoomChanges = null;

        foreach (ScheduledRoomChange change in roomChanges)
        {
            if (details.Roster.GetValueOrDefault(change.Seat)?.CharacterId != change.CharacterId || currentMember(change.Seat)?.CharacterId != change.CharacterId)
                continue;

            if ((change.Player ? PlayerLocation : Location(change.Seat)) is not { } location || location.Room != change.Room)
                continue;

            if (!change.Player)
                ActorMoved?.Invoke(change.Seat, location, true);

            RoomChanged?.Invoke(change.Seat);
        }
    }

    internal void SetPeriod(CampusPeriod period)
    {
        // 55E8E0 releases the roster's old point reservations before period placement.
        _roomPoints.Clear();
        SchoolDay.BeginPeriod(period);
        PeriodAppearanceChanged?.Invoke();
    }

    internal void Move(int seat, int room, Transform3D pose)
    {
        CampusActorLocation previous = _locations[seat];
        var location = new CampusActorLocation(room, pose);

        if (seat == details.PlayerSeat)
            SetPlayerLocation(location);

        Enter(seat, location);
        bool roomChanged = room != previous.Room;
        ActorMoved?.Invoke(seat, location, roomChanged);

        if (roomChanged)
            RoomChanged?.Invoke(seat);
    }

    internal void SetAutoPlayer(bool enabled, CampusActorLocation location)
    {
        if (enabled)
        {
            _locations.TryAdd(details.PlayerSeat, location);
            SchoolDay.UpdateRoom(details.PlayerSeat, location.Room);
        }
        else if (Remove(details.PlayerSeat))
        {
            PlayerTravel.ResetManualMotion();
            AutoPlayerRemoved?.Invoke();
        }
    }

    private IEnumerable<KeyValuePair<int, RosterMember>> Classmates()
    {
        return details.Roster.Where(rosterEntry => rosterEntry.Key != details.PlayerSeat).OrderBy(rosterEntry => rosterEntry.Key);
    }

    private void Enter(int seat, CampusActorLocation location)
    {
        _locations[seat] = location;
        SchoolDay.UpdateRoom(seat, location.Room);
    }

    internal bool Remove(int seat)
    {
        bool removed = _locations.Remove(seat);
        _motions.Remove(seat);

        return removed;
    }

    internal void RemoveClassmate(int seat, CampusAutonomy? autonomy)
    {
        details.Roster.Remove(seat);
        autonomy?.ForgetRemovedClassmate(seat);
        SchoolDay.Remove(seat);
        _morningArrivals.Remove(seat);
        _sundayReturnees.Remove(seat);
        _roomPoints.Remove(seat);
        Remove(seat);
    }

    internal void AddModuleClassmate(int seat, RosterMember member, CampusPeriod period)
    {
        details.Roster.Add(seat, member);
        int room = CampusSchedule.ActivityRoomId(period, details, member) ?? (int)(seat == GameSession.TeacherSeat ? CampusRoom.StaffRoom : CampusRoom.Classroom);
        SchoolDay.InitializeActorState(seat, (int)WardrobeSlot.Uniform, room);
        Place([new Placement(seat, room)], PlayerLocation.Room, PlayerLocation.Pose.Origin);
    }

    internal void SelectModulePlayer(int previousSeat, SelectedPlayerIdentity selected)
    {
        if (previousSeat != selected.Seat && details.Roster.ContainsKey(previousSeat))
            _locations.TryAdd(previousSeat, PlayerLocation);

        details.SelectedPlayer = selected;

        if (_locations.TryGetValue(selected.Seat, out CampusActorLocation location))
            PlayerLocation = location;
    }

    internal void DetachSchoolDay(CampusSocialState social)
    {
        if (ReferenceEquals(social.SchoolDay, SchoolDay))
            social.SchoolDay = null;
    }

    private readonly record struct ScheduledRoomChange(int Seat, Guid CharacterId, int Room, bool Player = false);
}