using AAReborn.AssetLoading;
using Godot;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;

namespace AAReborn.Gameplay.Campus;

internal sealed class CampusRoomState
{
    // Keep simultaneous door requests without letting speculative navigation monopolize the asset worker.
    private const int NavigationLookaheadLimit = 2;
    private readonly Queue<int> _anticipatedRooms = new(NavigationLookaheadLimit);
    private readonly Dictionary<int, CampusRoomNavigation?> _navigation = [];

    private NavigationRead? _preparingNavigation;
    private Dictionary<int, Room>? _rooms;
    private CampusRoomRoutes? _routes;

    internal Dictionary<int, Room> Rooms
    {
        get { return _rooms ??= ReadRooms(); }
    }

    internal CampusRoomRoutes Routes
    {
        get
        {
            return _routes ??= new CampusRoomRoutes(room => Rooms.GetValueOrDefault(room)?.Routes, Navigation, ReadRoomRoutes, ReadDismissalRooms)
            {
                AnticipateNavigation = AnticipateNavigation
            };
        }
    }

    internal Transform3D? KaraokeSeat(int chair) => Navigation((int)CampusRoom.Karaoke) is { } navigation && navigation.TryAnchor($"MP40_isu_GC_{chair:00}", out Transform3D pose) ? pose : null;

    internal IReadOnlyList<Transform3D> ClassmateSpawns(int roomId)
    {
        if (!Rooms.TryGetValue(roomId, out Room? room) || Navigation(roomId) is not { } navigation)
            return [];

        var camera = new RoomCameraFrame(room.Camera);

        return navigation.WalkableWanderPoints().OrderBy(camera.SpawnDistance).Select(CampusRoomRoutes.Upright).ToArray();
    }

    internal Transform3D? ArrivalSpawn(int room, int previousRoom, Transform3D previousSpawn, string? crossing)
    {
        CampusRoomNavigation? navigation = Navigation(room);

        if (crossing is not null)
            return Routes.Reciprocal(previousRoom, room, crossing) is { } anchor ? CampusRoomRoutes.Upright(anchor) : null;

        if (room == previousRoom)
            return previousSpawn;

        if (navigation is null)
            return Transform3D.Identity;

        // This authored anchor matches the player's feet in the morning station capture.
        if (room == (int)CampusRoom.Station && previousRoom < 0 && navigation.TryAnchor("MP39_URO_GC_07", out Transform3D stationArrival))
            return CampusRoomRoutes.Upright(stationArrival);

        var camera = new RoomCameraFrame(Rooms[room].Camera);
        ReadOnlySpan<CampusRoomAnchor> anchors = navigation.WanderAnchors;

        if (anchors.IsEmpty)
            return CampusRoomRoutes.Upright(Transform3D.Identity);

        Transform3D spawn = anchors[0].Pose;
        float closest = camera.SpawnDistance(spawn);

        foreach (ref readonly CampusRoomAnchor anchor in anchors[1..])
        {
            float distance = camera.SpawnDistance(anchor.Pose);

            if (distance.CompareTo(closest) >= 0)
                continue;

            spawn = anchor.Pose;
            closest = distance;
        }

        return CampusRoomRoutes.Upright(spawn);
    }

    internal void InstallInitial(Dictionary<int, Room>? rooms, Dictionary<int, CampusRoomNavigation>? arrivals)
    {
        _rooms ??= rooms;

        if (arrivals is null)
            return;

        foreach ((int roomId, CampusRoomNavigation navigation) in arrivals)
            _navigation.TryAdd(roomId, navigation);
    }

    internal bool HasNavigation(int roomId) => _navigation.ContainsKey(roomId);

    internal void InstallNavigation(int roomId, CampusRoomNavigation navigation)
    {
        _navigation.TryAdd(roomId, navigation);
    }

    private void AnticipateNavigation(int roomId)
    {
        if (_anticipatedRooms.Count < NavigationLookaheadLimit && _preparingNavigation?.RoomId != roomId && !HasNavigation(roomId) && !_anticipatedRooms.Contains(roomId))
            _anticipatedRooms.Enqueue(roomId);
    }

    internal bool PrepareNextNavigation(CampusAssetWorker worker)
    {
        if (worker.Busy)
            return false;

        while (_anticipatedRooms.TryDequeue(out int roomId))
        {
            if (HasNavigation(roomId) || !Rooms.TryGetValue(roomId, out Room? room))
                continue;

            var request = new NavigationRead(roomId, room);

            if (!worker.TryPrepare(request.Read, InstallPreparedNavigation))
                return false;

            _preparingNavigation = request;

            return true;
        }

        return false;
    }

    private void InstallPreparedNavigation(CampusRoomNavigation? navigation)
    {
        if (_preparingNavigation is { } request && navigation is not null)
            InstallNavigation(request.RoomId, navigation);

        _preparingNavigation = null;
    }

    internal void ClearNavigation()
    {
        _anticipatedRooms.Clear();
        _preparingNavigation = null;
        _navigation.Clear();
    }

    internal CampusRoomNavigation? Navigation(int roomId)
    {
        if (_navigation.TryGetValue(roomId, out CampusRoomNavigation? navigation))
            return navigation;

        if (Rooms.TryGetValue(roomId, out Room? room))
            try
            {
                navigation = _preparingNavigation is { } request && request.RoomId == roomId ? request.Read() : OriginalCampusNavigation.Read(room);
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
            {
                var navigationLoadFailureMessage = $"Could not read AA2 room {roomId} navigation. {error.Message}";
                Assets.Log?.Warn(navigationLoadFailureMessage);
            }

        _navigation.Add(roomId, navigation);

        return navigation;
    }

    private sealed class NavigationRead(int roomId, Room room)
    {
        // An early crossing can use the same decode even before the worker result is installed.
        private readonly Lazy<CampusRoomNavigation?> _navigation = new(() => OriginalCampusNavigation.Read(room));
        internal int RoomId { get; } = roomId;

        internal CampusRoomNavigation? Read() => _navigation.Value;
    }
}