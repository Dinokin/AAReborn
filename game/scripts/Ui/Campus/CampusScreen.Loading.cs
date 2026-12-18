using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int RoomArtBudget = 4;
    private readonly HashSet<CampusRoomView.RoomArtKey> _roomRequests = [];
    private readonly List<CampusRoomView.RoomArtKey> _warmRooms = new(RoomArtBudget);
    private int[] _arrivalRooms = [];
    private CampusAssetWorker? _assetWorker;
    private bool _departureInitialized;
    private PlayerAvatarPreparation? _playerPreparation;
    private bool _preparingDeparture;
    private RoomWindow? _roomWindow;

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
            WarmRoomArt(worker);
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

        if (WarmRoomArt(worker))
            return;

        foreach (int exit in _room.Routes.GetExits(_currentRoom))
        {
            if (_population.PrepareNextAvatar(worker, exit))
                return;
        }

        _population.PrepareNextAvatar(worker);
    }

    private bool WarmRoomArt(CampusAssetWorker worker)
    {
        bool changed = UpdateRoomWindow();
        _room.RetainRoomArt(_warmRooms, changed);

        if (!_preparingDeparture && Travel.NextRoom is { } travelRoom && PreparingDestinationAvatars(worker, travelRoom))
            return true;

        for (var index = 1; index < _warmRooms.Count; index++)
        {
            CampusRoomView.RoomArtKey key = _warmRooms[index];

            if (PrepareRoom(worker, key.RoomId, key.Evening))
                return true;
        }

        return false;
    }

    private bool UpdateRoomWindow()
    {
        bool evening = _room.PresentedEvening;
        int? destination = Travel.NextRoom;
        CampusPeriod nextPeriod = NextRequestedPeriod();
        int? activity = nextPeriod == CampusPeriod.Evening ? _details.Weekday == DayOfWeek.Sunday ? (int)CampusRoom.Station : _currentRoom : CampusSchedule.ActivityRoomId(nextPeriod, _details, _player);
        CampusRoomView.RoomArtKey? next = activity is { } room ? new CampusRoomView.RoomArtKey(room, nextPeriod == CampusPeriod.Evening) : null;
        var window = new RoomWindow(new CampusRoomView.RoomArtKey(_currentRoom, evening), destination, next);

        bool changed = _roomWindow != window;

        if (changed)
        {
            _roomWindow = window;
            _warmRooms.Clear();
            _warmRooms.Add(window.Current);

            if (destination is { } target)
                Include(new CampusRoomView.RoomArtKey(target, evening));

            if (next is { } scheduled)
                Include(scheduled);

            foreach (int exit in _room.Routes.GetExits(_currentRoom))
            {
                if (_warmRooms.Count == RoomArtBudget)
                    break;

                Include(new CampusRoomView.RoomArtKey(exit, evening));
            }

            _roomRequests.IntersectWith(_warmRooms);
        }

        return changed;

        void Include(CampusRoomView.RoomArtKey key)
        {
            if (!_warmRooms.Contains(key))
                _warmRooms.Add(key);
        }
    }

    private bool PrepareRoom(CampusAssetWorker worker, int roomId, bool evening)
    {
        var request = new CampusRoomView.RoomArtKey(roomId, evening);

        if (_roomRequests.Contains(request) || _room.PrepareRoomArt(roomId, evening) is not { } prepare || !worker.TryPrepare(prepare, InstallRoom))
            return false;

        _roomRequests.Add(request);

        return true;
    }

    private void InstallRoom(CampusRoomView.PreparedRoomArt? prepared)
    {
        if (prepared is null)
            return;

        bool changed = UpdateRoomWindow();

        if (_warmRooms.Contains(prepared.Key))
            _room.CachePreparedRoomArt(prepared);
        else
            prepared.Dispose();

        _room.RetainRoomArt(_warmRooms, changed);
    }

    private void ClearAssetPreparation()
    {
        _assetWorker?.Dispose();
        _assetWorker = null;
        _playerPreparation?.Prepared?.Dispose();
        _playerPreparation = null;
        _roomRequests.Clear();
        _roomWindow = null;
        _warmRooms.Clear();

        if (_preparingDeparture)
        {
            if (!_departureInitialized)
                _actor.Free();

            if (_population?.ConfiguredSchoolDay is { } day && ReferenceEquals(GameSession.Instance.Social.SchoolDay, day))
                GameSession.Instance.Social.SchoolDay = null;
        }
    }

    private readonly record struct RoomWindow(CampusRoomView.RoomArtKey Current, int? Destination, CampusRoomView.RoomArtKey? Activity);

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