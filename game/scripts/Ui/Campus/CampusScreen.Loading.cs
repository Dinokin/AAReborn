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
    private int[] _arrivalRooms = [];
    private CampusAssetWorker? _assetWorker;
    private bool _departureInitialized;
    private PlayerAvatarPreparation? _playerPreparation;
    private bool _preparingDeparture;

    internal bool HasPregnancyExpulsion => _initialPregnancyExpulsion is not null;

    internal bool DepartureReady { get; private set; }

    internal event Action? DeparturePrepared;

    internal void PrepareDeparture()
    {
        GameSession.Instance.AttachCampusClock(_periodClock, CanSaveSnapshot, CaptureSnapshot);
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
        CampusAssetWorker? worker = _assetWorker;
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
            {
                if (PrepareRoom(worker, exit, false))
                    return;
            }
    }

    private bool PrepareArrivalAssets(CampusAssetWorker worker)
    {
        var station = new CampusRoomView.RoomArtKey((int)CampusRoom.Station, false);
        int[] arrivalRooms = _arrivalRooms;

        if (!_roomRequests.Contains(station) && worker.TryPrepare(() => CampusRoomView.PreparedRoomArt.ReadInitial(station.RoomId, station.Evening, arrivalRooms), _room.CachePreparedRoomArt))
        {
            _roomRequests.Add(station);

            return true;
        }

        return PreparePlayer(worker, CharacterAppearanceState.Uniform);
    }

    private bool PreparePlayer(CampusAssetWorker worker, CharacterAppearanceState appearance)
    {
        if (_playerPreparation?.Matches(_player, appearance) == true)
            return false;

        var request = new PlayerAvatarPreparation(_player, appearance);

        if (!worker.TryPrepare(request.Read, request.Receive))
            return false;

        _playerPreparation?.Prepared?.Dispose();
        _playerPreparation = request;

        return true;
    }

    private CampusAvatar.Prepared? TakePreparedPlayer(CharacterAppearanceState appearance)
    {
        if (_playerPreparation is not { Prepared: { } prepared } request || !request.Matches(_player, appearance))
            return null;

        _playerPreparation = null;

        return prepared;
    }

    private bool PreparingDestinationAvatars(CampusAssetWorker worker, int destination)
    {
        CharacterAppearanceState appearance = _world.SchoolDay.AppearanceOnEntry(_details.PlayerSeat, destination);

        if (_avatar?.Appearance != appearance)
        {
            if (_playerPreparation is { } request && request.Matches(_player, appearance))
            {
                if (!request.Finished && worker.Busy)
                    return true;
            }
            else if (worker.Busy || PreparePlayer(worker, appearance))
            {
                return true;
            }
        }

        return _population.PrepareNextAvatar(worker, destination);
    }

    private void WarmCampusAssets()
    {
        if (_assetWorker is not { } worker || !RoomAvailable || _goingHome || _initialPregnancyExpulsion is not null)
            return;

        worker.InstallPrepared();

        if (worker.Busy)
            return;

        bool evening = Period == CampusPeriod.Evening;

        if (Travel.NextRoom is { } destination && (PreparingDestinationAvatars(worker, destination) || PrepareRoom(worker, destination, evening)))
            return;

        IReadOnlyList<int> exits = _room.Routes.GetExits(_currentRoom);

        foreach (int exit in exits)
        {
            if (PrepareRoom(worker, exit, evening))
                return;
        }

        foreach (int exit in exits)
        {
            if (_population.PrepareNextAvatar(worker, exit))
                return;
        }

        CampusPeriod nextPeriod = NextRequestedPeriod();

        if (nextPeriod == CampusPeriod.Evening)
        {
            int eveningRoom = _details.Weekday == DayOfWeek.Sunday ? (int)CampusRoom.Station : _currentRoom;

            if (PrepareRoom(worker, eveningRoom, true))
                return;
        }
        else if (CampusSchedule.ActivityRoomId(nextPeriod, _details, _player) is { } activityRoom && PrepareRoom(worker, activityRoom, false))
        {
            return;
        }

        if (_population.PrepareNextAvatar(worker))
            return;

        foreach (int roomId in _room.RoomIds)
        {
            if (PrepareRoom(worker, roomId, evening))
                return;
        }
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
        _playerPreparation?.Prepared?.Dispose();
        _playerPreparation = null;
        _roomRequests.Clear();

        if (_preparingDeparture)
        {
            if (!_departureInitialized)
                _actor.Free();

            if (_population?.ConfiguredSchoolDay is { } day && ReferenceEquals(GameSession.Instance.Social.SchoolDay, day))
                GameSession.Instance.Social.SchoolDay = null;
        }
    }

    private sealed class PlayerAvatarPreparation(RosterMember member, CharacterAppearanceState appearance)
    {
        private readonly AauMemberAppearance? _style = appearance.ResolveStyle(member);
        internal CampusAvatar.Prepared? Prepared { get; private set; }
        internal bool Finished { get; private set; }

        internal bool Matches(RosterMember player, CharacterAppearanceState desired) => ReferenceEquals(member, player) && appearance == desired && _style == desired.ResolveStyle(player);

        internal CampusAvatar.Prepared Read() => CampusAvatar.Prepare(member, appearance, _style);

        internal void Receive(CampusAvatar.Prepared? prepared)
        {
            Prepared = prepared;
            Finished = true;
        }
    }
}