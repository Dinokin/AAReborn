using AAReborn.AssetLoading;
using Godot;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;

namespace AAReborn.Gameplay.Campus;

internal sealed class CampusRoomState
{
    private readonly Dictionary<int, CampusRoomNavigation?> _navigation = [];

    private int? _anticipatedRoom;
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
        Transform3D spawn = navigation.WanderPoints.OrderBy(camera.SpawnDistance).FirstOrDefault(Transform3D.Identity);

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
        if (_anticipatedRoom is null && _preparingNavigation?.RoomId != roomId && !HasNavigation(roomId))
            _anticipatedRoom = roomId;
    }

    internal bool PrepareNextNavigation(CampusAssetWorker worker)
    {
        if (_anticipatedRoom is not { } roomId)
            return false;

        _anticipatedRoom = null;

        if (HasNavigation(roomId) || !Rooms.TryGetValue(roomId, out Room? room))
            return false;

        var request = new NavigationRead(roomId, room);

        if (!worker.TryPrepare(request.Read, InstallPreparedNavigation))
            return false;

        _preparingNavigation = request;

        return true;
    }

    private void InstallPreparedNavigation(CampusRoomNavigation? navigation)
    {
        if (_preparingNavigation is { } request && navigation is not null)
            InstallNavigation(request.RoomId, navigation);

        _preparingNavigation = null;
    }

    internal void ClearNavigation()
    {
        _anticipatedRoom = null;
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

        internal CampusRoomNavigation? Read()
        {
            return _navigation.Value;
        }
    }
}