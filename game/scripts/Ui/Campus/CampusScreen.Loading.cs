using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private readonly HashSet<CampusRoomView.RoomArtKey> _roomRequests = [];
    private CampusAssetWorker? _assetWorker;
    private bool _preparingDeparture;
    private int[] _arrivalRooms = [];
    private CampusAvatar.Prepared? _preparedPlayer;
    private bool _playerRequested;
    private bool _departureInitialized;

    internal bool HasPregnancyExpulsion => _initialPregnancyExpulsion is not null;

    internal bool DepartureReady
    {
        get; private set;
    }
    internal event Action? DeparturePrepared;

    internal void PrepareDeparture()
    {
        GameSession.Instance.AttachCampusClock(_periodClock);
        _preparingDeparture = true;
        _arrivalRooms = CampusWorld.ArrivalRooms(_details);
        Hide();
    }

    internal void FinishDeparture()
    {
        _preparingDeparture = false;
        _arrivalRooms = [];
        if (RoomAvailable)
        {
            _population.DeferVisibleAvatarAssembly = false;
            ShowClassmates();
            PauseRoomActors(false);
        }

        SetProcessInput(true);
        SetProcessUnhandledInput(true);
        Show();
    }

    private void WarmDeparture()
    {
        var worker = _assetWorker;
        worker?.InstallPrepared();
        if (worker?.Busy == true)
            return;

        if (!_departureInitialized)
        {
            if (worker is not null && PrepareArrivalAssets(worker))
                return;

            InitializeCampus();
            _departureInitialized = true;
            if (RoomAvailable)
                PauseRoomActors(true);
        }

        if (worker is not null && RoomAvailable && _population.PrepareNextAvatar(worker, _currentRoom))
            return;

        if (!DepartureReady)
        {
            DepartureReady = true;
            DeparturePrepared?.Invoke();

            return;
        }

        if (worker is not null && RoomAvailable)
            foreach (int exit in _room.Routes.GetExits(_currentRoom))
                if (PrepareRoom(worker, exit, evening: false))
                    return;
    }

    private bool PrepareArrivalAssets(CampusAssetWorker worker)
    {
        var station = new CampusRoomView.RoomArtKey((int)CampusRoom.Station, Evening: false);
        var arrivalRooms = _arrivalRooms;
        if (!_roomRequests.Contains(station) && worker.TryPrepare(() => CampusRoomView.PreparedRoomArt.ReadInitial(station.RoomId, station.Evening, arrivalRooms), _room.CachePreparedRoomArt))
        {
            _roomRequests.Add(station);

            return true;
        }

        if (_playerRequested)
            return false;

        var player = _player;
        if (!worker.TryPrepare(() => CampusAvatar.Prepare(player, CharacterAppearanceState.Uniform), prepared => _preparedPlayer = prepared))
            return false;

        _playerRequested = true;

        return true;
    }

    private CampusAvatar.Prepared? TakePreparedPlayer()
    {
        var prepared = _preparedPlayer;
        _preparedPlayer = null;
        return prepared;
    }

    private void WarmCampusAssets()
    {
        if (_assetWorker is not { } worker || !RoomAvailable || _goingHome || _initialPregnancyExpulsion is not null)
            return;

        worker.InstallPrepared();
        if (worker.Busy)
            return;

        bool evening = Period == CampusPeriod.Evening;
        if (Travel.NextRoom is { } destination && PrepareRoom(worker, destination, evening))
            return;

        var exits = _room.Routes.GetExits(_currentRoom);
        foreach (int exit in exits)
            if (PrepareRoom(worker, exit, evening))
                return;

        foreach (int exit in exits)
            if (_population.PrepareNextAvatar(worker, exit))
                return;

        var nextPeriod = NextRequestedPeriod();
        if (nextPeriod == CampusPeriod.Evening)
        {
            int eveningRoom = _details.Weekday == DayOfWeek.Sunday ? (int)CampusRoom.Station : _currentRoom;
            if (PrepareRoom(worker, eveningRoom, evening: true))
                return;
        }
        else if (CampusSchedule.ActivityRoomId(nextPeriod, _details, _player) is { } activityRoom && PrepareRoom(worker, activityRoom, evening: false))
        {
            return;
        }

        if (_population.PrepareNextAvatar(worker))
            return;

        foreach (int roomId in _room.RoomIds)
            if (PrepareRoom(worker, roomId, evening))
                return;
    }

    private bool PrepareRoom(CampusAssetWorker worker, int roomId, bool evening)
    {
        var request = new CampusRoomView.RoomArtKey(roomId, evening);
        if (_roomRequests.Contains(request) || _room.PrepareRoomArt(roomId, evening) is not { } prepare || !worker.TryPrepare(prepare, _room.CachePreparedRoomArt))
            return false;

        _roomRequests.Add(request);

        return true;
    }

    private void ClearAssetPreparation()
    {
        _assetWorker?.Dispose();
        _assetWorker = null;
        _preparedPlayer?.Dispose();
        _preparedPlayer = null;
        _roomRequests.Clear();
        if (_preparingDeparture)
        {
            if (!_departureInitialized)
                _actor.Free();

            if (_population?.ConfiguredSchoolDay is { } day && ReferenceEquals(GameSession.Instance.Social.SchoolDay, day))
                GameSession.Instance.Social.SchoolDay = null;
        }
    }
}
