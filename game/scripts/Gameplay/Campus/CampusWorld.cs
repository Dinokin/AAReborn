using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.AI;
using AAReborn.Content.Original;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusActorLocation(int Room, Transform3D Pose);
internal readonly record struct CampusControllerMotion(bool Walking, bool Running, float Rate);

internal readonly record struct CampusActorMotion(bool Walking, bool Running = false)
{
    internal int Action { get; init; } = (int)CampusAction.None;
    internal int Partner { get; init; } = -1;
    internal CampusGesture? Gesture
    {
        get; init;
    }
    internal float Rate { get; init; } = 1f;
    internal CampusEyeExpression EyeExpression { get; init; }
}

internal sealed record CampusMovementSources(Func<OriginalPersonalityCatalog> ReadPersonalities, Func<float?> ReadPlayerSpeedMultiplier);

internal sealed partial class CampusWorld(ClassData details, CampusRoomRoutes routes, Func<int, IReadOnlyList<Transform3D>> spawnAnchors, CampusMovementSources movement)
{
    private const float Spacing = 32;
    // Public rooms from the Monday morning capture, with a classroom stop for the test.
    private static readonly int[] InitialPlacementRooms = [(int)CampusRoom.CampusRoute, (int)CampusRoom.BuildingEntrance, (int)CampusRoom.ClassroomFront, (int)CampusRoom.Classroom, (int)CampusRoom.CafeteriaFront, (int)CampusRoom.AthleticField];
    private readonly Dictionary<int, CampusActorLocation> _locations = [];
    private readonly Dictionary<int, IReadOnlyList<Transform3D>> _anchors = [];
    private readonly Dictionary<int, CampusActorMotion> _motions = [];
    private readonly Dictionary<int, CampusRoomPointReservation> _roomPoints = [];
    private List<ScheduledRoomChange>? _scheduledRoomChanges;
    private Vector3? _preservedPlayerPosition;

    internal IReadOnlyDictionary<int, CampusActorLocation> Locations => _locations;
    internal CampusSchoolDay SchoolDay { get; } = new(details);
    internal CampusPlayerTravel PlayerTravel { get; } = new(routes);
    internal CampusRoomRoutes Routes => routes;
    internal bool HasAutoPlayer => _locations.ContainsKey(details.PlayerSeat);
    internal CampusActorLocation PlayerLocation
    {
        get; private set;
    }

    internal event Action<int, CampusActorLocation, bool>? ActorMoved;
    internal event Action<int>? RoomChanged;
    internal event Action<int, bool>? MotionChanged;
    internal event Action? PeriodAppearanceChanged;
    internal event Action? AutoPlayerRemoved;

    internal CampusActorLocation? Location(int seat)
    {
        return _locations.TryGetValue(seat, out var location) ? location : null;
    }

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

        var placements = Classmates().Select(InitialPlacement);
        Place(placements, playerLocation.Room, playerLocation.Pose.Origin);

        Placement InitialPlacement(KeyValuePair<int, RosterMember> classmate, int ordinal)
        {
            return new(classmate.Key, classmate.Key == GameSession.TeacherSeat ? (int)CampusRoom.StaffRoom : InitialPlacementRooms[ordinal % InitialPlacementRooms.Length]);
        }
    }

    internal CampusWorldCheckpoint CaptureCheckpoint()
    {
        return new(SchoolDay.CaptureCheckpoint(), PlayerTravel.CaptureCheckpoint(), new Dictionary<int, CampusActorMotion>(_motions), new Dictionary<int, CampusRoomPointReservation>(_roomPoints))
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
    }

    internal void RestoreCheckpoint(CampusWorldCheckpoint checkpoint, CampusSocialState social)
    {
        _scheduledRoomChanges = null;
        PlayerLocation = checkpoint.PlayerLocation;
        _locations.Clear();
        foreach (var (seat, location) in checkpoint.Locations)
            _locations.Add(seat, location);

        SchoolDay.RestoreCheckpoint(checkpoint.SchoolDay);
        PlayerTravel.RestoreCheckpoint(checkpoint.PlayerTravel);

        _motions.Clear();
        foreach (var (seat, motion) in checkpoint.Motions)
            _motions.Add(seat, motion);

        _roomPoints.Clear();
        foreach (var (seat, reservation) in checkpoint.RoomPoints)
            _roomPoints.Add(seat, reservation);

        _preservedPlayerPosition = checkpoint.PreservedPlayerPosition;
        _morningArrivals.Clear();
        foreach (var (seat, arrival) in checkpoint.PendingArrivals)
            _morningArrivals.Add(seat, arrival);

        _arrivalSocial = social;
        _arrivalDraw = CampusRandom.Draw;
        _arrivalPlayerRoom = checkpoint.ArrivalPlayerRoom;
        _sundayReturnees.Clear();
        foreach (var (seat, anchor) in checkpoint.SundayReturnees)
            if (details.Roster.ContainsKey(seat))
                _sundayReturnees.Add(seat, anchor);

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
        var facing = new Basis(Vector3.Up, yaw).ScaledLocal(PlayerLocation.Pose.Basis.Scale);
        SetPlayerPose(new(facing, PlayerLocation.Pose.Origin));
    }

    internal void SetPlayerLocation(CampusActorLocation location)
    {
        PlayerLocation = location;
    }

    internal void EnterPlayerRoom(int room, Transform3D pose, bool deferRoomChange = false)
    {
        int previousRoom = PlayerLocation.Room;
        PlayerLocation = new(room, pose);
        int player = details.PlayerSeat;
        SchoolDay.UpdateRoom(player, room);
        if (room == previousRoom)
            return;

        if (deferRoomChange)
            (_scheduledRoomChanges ??= []).Add(new(player, details.Roster[player].CharacterId, room, Player: true));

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
            SetPlayerPose(new(PlayerLocation.Pose.Basis, preserved));
            _preservedPlayerPosition = null;
        }

        Placement? ScheduledPlacement(KeyValuePair<int, RosterMember> classmate)
        {
            if (CampusSchedule.ActivityRoomId(period, details, classmate.Value) is not { } room)
                return null;
            if (collectRoomChanges && _locations.TryGetValue(classmate.Key, out var previous) && previous.Room != room)
                (_scheduledRoomChanges ??= []).Add(new(classmate.Key, classmate.Value.CharacterId, room));

            return new(classmate.Key, room);
        }
    }

    internal static Basis AffectionFacing(int action, Basis initiator, Basis recipient)
    {
        // 56DAD0 uses the second clip actor's facing. Request Kiss passes the requester second.
        return action == (int)CampusAction.RequestKiss ? initiator : recipient;
    }

    private readonly record struct ScheduledRoomChange(int Seat, Guid CharacterId, int Room, bool Player = false);

    internal void PublishScheduledRoomChanges(Func<int, RosterMember?> currentMember)
    {
        if (_scheduledRoomChanges is not { } roomChanges)
            return;

        _scheduledRoomChanges = null;
        foreach (var change in roomChanges)
        {
            if (details.Roster.GetValueOrDefault(change.Seat)?.CharacterId != change.CharacterId ||
                currentMember(change.Seat)?.CharacterId != change.CharacterId)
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
        var previous = _locations[seat];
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
        return details.Roster.Where(
            rosterEntry => rosterEntry.Key != details.PlayerSeat).OrderBy(
                rosterEntry => rosterEntry.Key);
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
        Place([new(seat, room)], PlayerLocation.Room, PlayerLocation.Pose.Origin);
    }

    internal void SelectModulePlayer(int previousSeat, SelectedPlayerIdentity selected)
    {
        if (previousSeat != selected.Seat && details.Roster.ContainsKey(previousSeat))
            _locations.TryAdd(previousSeat, PlayerLocation);

        details.SelectedPlayer = selected;
        if (_locations.TryGetValue(selected.Seat, out var location))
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

    internal CampusActorMotion Motion(int seat)
    {
        return _motions.GetValueOrDefault(seat, new(false, false));
    }

    private sealed record Placement(int Seat, int Room);

    internal CampusRoomAnchor? ReserveRoomPoint(int seat, int room, Func<int> draw)
    {
        // 558420 releases the previous point before 505F70 filters and shuffles the authored URO list.
        _roomPoints.Remove(seat);
        var occupied = _roomPoints.Values.Where(reservation => reservation.Room == room).Select(reservation => reservation.Anchor).ToHashSet();
        var candidates = routes.WanderAnchors(room).Where(anchor => !occupied.Contains(anchor.Name)).ToArray();
        if (candidates.Length == 0)
            return null;

        var point = candidates[CampusRandom.FirstShuffledIndex(candidates.Length, draw)];
        _roomPoints.Add(seat, new(room, point.Name));

        return point;
    }

    private void ReservePlacementPoint(int seat, CampusActorLocation location)
    {
        // Sampled spawn poses project onto the floor without changing the authored point's X/Z.
        _roomPoints.Remove(seat);
        var position = location.Pose.Origin;
        foreach (var anchor in routes.WanderAnchors(location.Room))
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
        var requestedPlacements = assignments.ToArray();
        var moving = requestedPlacements.Select(
            placement => placement.Seat).ToHashSet();
        var stationary = _locations.Where(
            locationEntry => !moving.Contains(locationEntry.Key))
            .Select(
                locationEntry => locationEntry.Value);
        var playerPose = new Transform3D(Basis.Identity, playerPosition);
        var playerLocation = new CampusActorLocation(playerRoomId, playerPose);
        var occupied = stationary.Append(playerLocation)
            .ToLookup(
                location => location.Room,
                location => location.Pose.Origin)
            .ToDictionary(
                group => group.Key,
                group => group.ToList());

        foreach (var (seat, requestedRoom) in requestedPlacements)
        {
            int placementRoomId = requestedRoom;
            var anchors = Anchors(placementRoomId);
            if (anchors.Count == 0)
            {
                if (_locations.ContainsKey(seat))
                {
                    continue;
                }

                placementRoomId = playerRoomId;
                anchors = Anchors(placementRoomId);
                if (anchors.Count == 0)
                {
                    continue;
                }
            }
            if (!occupied.TryGetValue(placementRoomId, out var used))
            {
                used = [];
                occupied.Add(placementRoomId, used);
            }

            var spawn = SelectSpawn(anchors, used, draw);
            used.Add(spawn.Origin);
            var location = new CampusActorLocation(placementRoomId, spawn);
            Enter(seat, location);
            ReservePlacementPoint(seat, location);
        }
    }

    private static Transform3D SelectSpawn(IReadOnlyList<Transform3D> anchors, List<Vector3> occupied, Func<int>? draw)
    {
        if (draw is not null)
        {
            // 505F70 removes occupied points and 5064E0 shuffles the remainder before choosing the first.
            // DEVIATION: original tracks authored point IDs; now compares walkable poses. Reason: the campus world stores positions and rooms.
            var candidates = anchors.Where(anchor => !occupied.Contains(anchor.Origin)).ToArray();

            if (candidates.Length > 0)
                return candidates[CampusRandom.FirstShuffledIndex(candidates.Length, draw)];
        }

        var best = anchors[0];
        float bestSpace = -1;
        foreach (var anchor in anchors)
        {
            float space = occupied.Count == 0 ? float.PositiveInfinity : occupied.Min(point => point.DistanceSquaredTo(anchor.Origin));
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
        if (!_anchors.TryGetValue(roomId, out var anchors))
        {
            anchors = spawnAnchors(roomId);
            _anchors.Add(roomId, anchors);
        }

        return anchors;
    }
}
