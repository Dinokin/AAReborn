using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusActorLocation(int Room, Transform3D Pose);
internal readonly record struct CampusControllerMotion(bool Walking, bool Running, float Rate);

internal readonly record struct CampusActorMotion(bool Walking, bool Running = false)
{
    internal int Action { get; init; } = (int)CampusAction.None;
    internal int Partner { get; init; } = -1;

    internal CampusGesture? Gesture { get; init; }

    internal float Rate { get; init; } = 1f;
    internal CampusEyeExpression EyeExpression { get; init; }
}

internal sealed record CampusMovementSources(Func<OriginalPersonalityCatalog> ReadPersonalities, Func<float?> ReadPlayerSpeedMultiplier);

internal sealed partial class CampusWorld(ClassData details, CampusRoomRoutes routes, Func<int, IReadOnlyList<Transform3D>> spawnAnchors, CampusMovementSources movement)
{
    private const float Spacing = 32;
    private const int StackAnchorLimit = 256;

    // Public rooms from the Monday morning capture, with a classroom stop for the test.
    private static readonly int[] InitialPlacementRooms = [(int)CampusRoom.CampusRoute, (int)CampusRoom.BuildingEntrance, (int)CampusRoom.ClassroomFront, (int)CampusRoom.Classroom, (int)CampusRoom.CafeteriaFront, (int)CampusRoom.AthleticField];
    private readonly Dictionary<int, IReadOnlyList<Transform3D>> _anchors = [];
    private readonly Dictionary<int, CampusActorLocation> _locations = [];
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

    internal static Basis AffectionFacing(int action, Basis initiator, Basis recipient) =>
        // 56DAD0 uses the second clip actor's facing. Request Kiss passes the requester second.
        action == (int)CampusAction.RequestKiss ? initiator : recipient;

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

    internal void SetMotion(int seat, CampusActorMotion motion, bool selectGesture = false)
    {
        _motions[seat] = motion;
        MotionChanged?.Invoke(seat, selectGesture);
    }

    internal CampusActorMotion Motion(int seat) => _motions.GetValueOrDefault(seat, new CampusActorMotion(false));

    internal CampusRoomAnchor? ReserveRoomPoint(int seat, int room, Func<int> draw)
    {
        // 558420 releases the previous point before 505F70 filters and shuffles the authored URO list.
        _roomPoints.Remove(seat);
        _occupiedRoomPoints.Clear();

        foreach (CampusRoomPointReservation reservation in _roomPoints.Values)
        {
            if (reservation.Room == room)
                _occupiedRoomPoints.Add(reservation.Anchor);
        }

        ReadOnlySpan<CampusRoomAnchor> anchors = routes.WanderAnchors(room);
        Span<int> candidates = anchors.Length <= StackAnchorLimit ? stackalloc int[anchors.Length] : new int[anchors.Length];
        var count = 0;

        for (var index = 0; index < anchors.Length; index++)
        {
            if (!_occupiedRoomPoints.Contains(anchors[index].Name))
                candidates[count++] = index;
        }

        if (count == 0)
            return null;

        CampusRoomAnchor point = anchors[candidates[CampusRandom.FirstShuffledIndex(count, draw)]];
        _roomPoints.Add(seat, new CampusRoomPointReservation(room, point.Name));

        return point;
    }

    private void ReservePlacementPoint(int seat, CampusActorLocation location)
    {
        // Sampled spawn poses project onto the floor without changing the authored point's X/Z.
        _roomPoints.Remove(seat);
        Vector3 position = location.Pose.Origin;

        foreach (CampusRoomAnchor anchor in routes.WanderAnchors(location.Room))
        {
            if (!Mathf.IsEqualApprox(anchor.Pose.Origin.X, position.X) || !Mathf.IsEqualApprox(anchor.Pose.Origin.Z, position.Z))
                continue;

            var reservation = new CampusRoomPointReservation(location.Room, anchor.Name);

            if (!_roomPoints.ContainsValue(reservation))
                _roomPoints.Add(seat, reservation);

            return;
        }
    }

    private void Place(IEnumerable<Placement> assignments, int playerRoomId, Vector3 playerPosition, Func<int>? draw = null)
    {
        Placement[] requestedPlacements = assignments.ToArray();
        var moving = requestedPlacements.Select(placement => placement.Seat).ToHashSet();
        var occupied = new Dictionary<int, List<Vector3>>();

        foreach ((int seat, CampusActorLocation location) in _locations)
        {
            if (!moving.Contains(seat))
                OccupiedPositions(location.Room).Add(location.Pose.Origin);
        }

        OccupiedPositions(playerRoomId).Add(playerPosition);

        foreach ((int seat, int requestedRoom) in requestedPlacements)
        {
            int placementRoomId = requestedRoom;
            IReadOnlyList<Transform3D> anchors = Anchors(placementRoomId);

            if (anchors.Count == 0)
            {
                if (_locations.ContainsKey(seat))
                    continue;

                placementRoomId = playerRoomId;
                anchors = Anchors(placementRoomId);

                if (anchors.Count == 0)
                    continue;
            }

            List<Vector3> used = OccupiedPositions(placementRoomId);
            Transform3D spawn = SelectSpawn(anchors, used, draw);
            used.Add(spawn.Origin);
            var location = new CampusActorLocation(placementRoomId, spawn);
            Enter(seat, location);
            ReservePlacementPoint(seat, location);
        }

        List<Vector3> OccupiedPositions(int room)
        {
            if (!occupied.TryGetValue(room, out List<Vector3>? positions))
            {
                positions = [];
                occupied.Add(room, positions);
            }

            return positions;
        }
    }

    private static Transform3D SelectSpawn(IReadOnlyList<Transform3D> anchors, List<Vector3> occupied, Func<int>? draw)
    {
        if (draw is not null)
        {
            // 505F70 removes occupied points and 5064E0 shuffles the remainder before choosing the first.
            // DEVIATION: original tracks authored point IDs; now compares walkable poses. Reason: the campus world stores positions and rooms.
            Span<int> candidates = anchors.Count <= StackAnchorLimit ? stackalloc int[anchors.Count] : new int[anchors.Count];
            var count = 0;

            for (var index = 0; index < anchors.Count; index++)
            {
                if (!occupied.Contains(anchors[index].Origin))
                    candidates[count++] = index;
            }

            if (count > 0)
                return anchors[candidates[CampusRandom.FirstShuffledIndex(count, draw)]];
        }

        Transform3D best = anchors[0];
        float bestSpace = -1;

        foreach (Transform3D anchor in anchors)
        {
            float space = float.PositiveInfinity;

            foreach (Vector3 point in occupied)
                space = Math.Min(space, point.DistanceSquaredTo(anchor.Origin));

            if (space <= bestSpace)
                continue;

            best = anchor;
            bestSpace = space;

            if (space >= Spacing * Spacing)
                break;
        }

        return best;
    }

    internal IReadOnlyList<Transform3D> Anchors(int roomId)
    {
        if (!_anchors.TryGetValue(roomId, out IReadOnlyList<Transform3D>? anchors))
        {
            anchors = spawnAnchors(roomId);
            _anchors.Add(roomId, anchors);
        }

        return anchors;
    }

    private readonly record struct ScheduledRoomChange(int Seat, Guid CharacterId, int Room, bool Player = false);

    private sealed record Placement(int Seat, int Room);
}