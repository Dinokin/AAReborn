using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering.Characters.LowDetail;
using AAReborn.Rendering.Rooms;
using AAReborn.Settings;
using static AAReborn.Rendering.Rooms.CampusRoomArt;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int RoomArtBudget = 7;
    private const int FirstAnticipatedRoom = 1;
    private static bool _planningWarmed;
    private readonly HashSet<RoomArtKey> _roomRequests = [];
    private readonly List<RoomArtKey> _warmRooms = new(RoomArtBudget);
    private int[]? _arrivalRooms;
    private CampusAssetWorker? _assetWorker;
    private bool _departureInitialized;
    private int _nextWarmRoom;
    private PlayerAvatarPreparation? _playerPreparation;
    private bool _preparingDeparture;
    private RoomArtKey? _preparingRoom;
    private RoomWindow? _roomWindow;

    internal bool HasPregnancyExpulsion => _initialPregnancyExpulsion is not null;

    internal bool DepartureReady { get; private set; }

    internal bool Resuming { get; private set; }

    internal event Action? DeparturePrepared;

    internal void PrepareDeparture(bool resuming = false)
    {
        GameSession.Instance.AttachCampus(_simulation, CanSaveSnapshot, CaptureVisibleState);
        _preparingDeparture = true;
        Resuming = resuming;

        if (!resuming && !GameSettings.Instance.HighPolyCampus)
            _arrivalRooms = CampusWorld.ArrivalRooms(_details);

        Hide();
    }

    internal void FinishDeparture()
    {
        _preparingDeparture = false;
        _arrivalRooms = null;

        if (RoomAvailable)
        {
            _population.DeferVisibleAvatarAssembly = false;
            ShowClassmates();
            PauseRoomActors(false);
        }

        SetProcessInput(true);
        SetProcessUnhandledKeyInput(true);
        Show();

        if (_restoredHud is { } hud)
        {
            _restoredHud = null;
            _hud.RestoreCheckpoint(hud);
            UpdateClassmateRing();
        }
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
            {
                PauseRoomActors(true);

                if (!_planningWarmed && GameSettings.Instance.HighPolyCampus)
                {
                    // Build the shared relationship snapshots and JIT the first planning copy behind the loading screen.
                    _ = GameSession.Instance.Social.CapturePlanningState(null);
                    _planningWarmed = true;
                }
            }
        }

        if (!DepartureReady && RoomAvailable)
        {
            bool highPoly = GameSettings.Instance.HighPolyCampus;

            if (worker is not null && _population.PrepareNextAvatar(worker, highPoly ? null : _currentRoom))
                return;

            if (!highPoly && worker is not null && _population.PreparingCheckpointAvatars(worker))
                return;

            if (highPoly && _population.PreparingModels(_avatar))
                return;
        }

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
        if (Resuming && !GameSettings.Instance.HighPolyCampus)
            return false;

        var initial = new RoomArtKey(_resumeSnapshot?.World.PlayerLocation.Room ?? (int)CampusRoom.Station, Period == CampusPeriod.Evening);
        int[]? arrivalRooms = _arrivalRooms;

        if (!_roomRequests.Contains(initial) && worker.TryPrepare(() => PreparedRoomArt.ReadInitial(initial.RoomId, initial.Evening, arrivalRooms), _room.Art.CachePreparedRoomArt))
        {
            _roomRequests.Add(initial);

            return true;
        }

        if (_resumeSnapshot?.World.SchoolDay.Students.GetValueOrDefault(_details.PlayerSeat) is { } player)
            return PreparePlayer(worker, new CharacterAppearanceState(player.Outfit, player.Clothing, _player.ActiveAauAppearance, player.Skirt));

        return !Resuming && PreparePlayer(worker, CharacterAppearanceState.Uniform);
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

    private RoomArtKey DestinationArt(int destination) => new(destination, Period == CampusPeriod.Evening);

    private bool PreparingDestination(CampusAssetWorker worker, int destination)
    {
        if (PrepareRoom(worker, DestinationArt(destination)))
            return true;

        CharacterAppearanceState appearance = _world.SchoolDay.AppearanceOnEntry(_details.PlayerSeat, destination);

        if (_avatar?.CanReuseAppearance(appearance) != true)
        {
            if (_population.AlternatePlayer is { } alternate && alternate.Appearance == appearance)
                return (GameSettings.Instance.HighPolyCampus && alternate.PreparingCampusModel) || _population.PrepareNextAvatar(worker, destination);

            if (_playerPreparation is { } request && request.Matches(_player, appearance))
            {
                if (!request.Finished && worker.Busy)
                    return true;

                if (GameSettings.Instance.HighPolyCampus && TakePreparedPlayer(appearance) is { } prepared)
                {
                    CampusAvatar incoming;

                    try
                    {
                        incoming = CampusAvatar.Build(prepared);
                    }
                    catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
                    {
                        // Leave the failed request complete so the ordinary arrival path can report the asset error.
                        request.Receive(null);
                        _playerPreparation = request;

                        return false;
                    }

                    incoming.UsesRosterClock = true;
                    incoming.SetRoomFootwear(destination);
                    _population.ParkPlayer(incoming);
                    _actor.AddChild(incoming);

                    return true;
                }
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
        _additionalOpeningWorker?.InstallPrepared();

        if (_assetWorker is not { } worker || !RoomAvailable || _goingHome || _initialPregnancyExpulsion is not null)
            return;

        worker.InstallPrepared();

        if (worker.Busy)
            return;

        // Distant avatars can stay unloaded throughout an encounter.
        bool adjacentOnly = HasActiveEncounter && !GameSettings.Instance.HighPolyCampus;
        bool avatarsReady = _population.AvatarsReady || (adjacentOnly && _population.NearbyAvatarsReady);

        if (!avatarsReady && _population.PrepareNextAvatar(worker, _currentRoom))
            return;

        if (WarmRoomArt(worker) || avatarsReady)
            return;

        _population.PrepareNextAvatar(worker, exits: _room.Routes.GetExits(_currentRoom), adjacentOnly: adjacentOnly);
    }

    private bool WarmRoomArt(CampusAssetWorker worker)
    {
        bool changed = UpdateRoomWindow();
        _room.Art.RetainRoomArt(_warmRooms, changed);

        if (!_preparingDeparture && _roomWindow?.Destination is { } destination)
        {
            if (PreparingDestination(worker, destination.RoomId))
                return true;

            if (_nextWarmRoom == FirstAnticipatedRoom && destination != _warmRooms[0])
                _nextWarmRoom++;
        }

        if (!_preparingDeparture && !GameSettings.Instance.HighPolyCampus && _autonomy is { } autonomy && _population.PrepareArrivingAvatar(worker, autonomy.ApproachingRoomSeats(_currentRoom)))
            return true;

        if (PrepareApproachingPartner(worker, _conversationPartnerPreparation) || PrepareApproachingPartner(worker, _interruptionPartnerPreparation))
            return true;

        // Keep the worker available for the approached actors as their source buffers become ready.
        if (_conversation?.PartnerPreparation is not null || _conversationPartnerPreparation is { PrebuildOpening: true, OpeningStarted: false } || _interruptionPartnerPreparation is { PrebuildOpening: true, OpeningStarted: false })
            return true;

        if (!_preparingDeparture && _room.CampusRooms.PrepareNextNavigation(worker))
            return true;

        while (_nextWarmRoom < _warmRooms.Count)
        {
            if (PrepareRoom(worker, _warmRooms[_nextWarmRoom]))
                return true;

            _nextWarmRoom++;
        }

        return false;
    }

    private bool UpdateRoomWindow()
    {
        bool evening = _room.PresentedEvening;
        RoomArtKey? destination = Travel.NextRoom is { } travelRoom ? DestinationArt(travelRoom) : null;
        RoomArtKey? encounter = (_worldEncounter ?? _conversation?.InitialReply?.Encounter) is { } active ? DestinationArt(active.EncounterRoom) : null;
        CampusPeriod nextPeriod = _simulation.NextRequestedPeriod();
        int? activity = nextPeriod == CampusPeriod.Evening ? _details.Weekday == DayOfWeek.Sunday ? (int)CampusRoom.Station : _currentRoom : CampusSchedule.ActivityRoomId(nextPeriod, _details, _player);
        RoomArtKey? next = activity is { } room ? new RoomArtKey(room, nextPeriod == CampusPeriod.Evening) : null;
        var window = new RoomWindow(new RoomArtKey(_room.PresentedRoom, evening), destination, encounter, next);

        bool changed = _roomWindow != window;

        if (changed)
        {
            if (_roomWindow?.Destination != destination)
                _population.SetDestination(destination?.RoomId);

            _roomWindow = window;
            _warmRooms.Clear();
            _warmRooms.Add(window.Current);
            _nextWarmRoom = FirstAnticipatedRoom;

            if (destination is { } target)
                Include(target);

            if (encounter is { } backdrop)
                Include(backdrop);

            if (next is { } scheduled)
                Include(scheduled);

            foreach (int exit in _room.Routes.GetExits(window.Current.RoomId))
            {
                if (_warmRooms.Count == RoomArtBudget)
                    break;

                Include(new RoomArtKey(exit, evening));
            }

            _roomRequests.IntersectWith(_warmRooms);
        }

        return changed;

        void Include(RoomArtKey key)
        {
            if (!_warmRooms.Contains(key))
                _warmRooms.Add(key);
        }
    }

    private bool PrepareRoom(CampusAssetWorker worker, RoomArtKey request)
    {
        if (_roomRequests.Contains(request))
            return false;

        if (worker.Busy)
            return true;

        if (_room.Art.PrepareRoomArt(request.RoomId, request.Evening) is not { } prepare)
        {
            _roomRequests.Add(request);

            return false;
        }

        if (!worker.TryPrepare(prepare, InstallRoom))
            return false;

        _preparingRoom = request;

        return true;
    }

    private void InstallRoom(PreparedRoomArt? prepared)
    {
        if (_preparingRoom is not { } request)
        {
            prepared?.Dispose();

            return;
        }

        _preparingRoom = null;
        bool changed = UpdateRoomWindow();

        if (_warmRooms.Contains(request))
        {
            // A failed read must let the crossing try the normal load path instead of waiting forever.
            _roomRequests.Add(request);
            _room.Art.CachePreparedRoomArt(prepared);
        }
        else
        {
            prepared?.Dispose();
        }

        _room.Art.RetainRoomArt(_warmRooms, changed);
    }

    private void ClearAssetPreparation()
    {
        _additionalOpeningWorker?.Dispose();
        _additionalOpeningWorker = null;
        _assetWorker?.Dispose();
        _assetWorker = null;
        _playerPreparation?.Prepared?.Dispose();
        _playerPreparation = null;
        _preparingRoom = null;
        _roomRequests.Clear();
        _roomWindow = null;
        _warmRooms.Clear();
    }

    private readonly record struct RoomWindow(RoomArtKey Current, RoomArtKey? Destination, RoomArtKey? Encounter, RoomArtKey? Activity);

    private sealed class PlayerAvatarPreparation(RosterMember member, CharacterAppearanceState appearance)
    {
        private readonly CampusAvatar.Preparation _mode = CampusAvatar.CurrentPreparation;
        private readonly AauMemberAppearance? _style = appearance.ResolveStyle(member);
        internal CampusAvatar.Prepared? Prepared { get; private set; }
        internal bool Finished { get; private set; }

        internal bool Matches(RosterMember player, CharacterAppearanceState desired) => _mode == CampusAvatar.CurrentPreparation && ReferenceEquals(member, player) && appearance == desired && _style == desired.ResolveStyle(player);

        internal CampusAvatar.Prepared Read() => CampusAvatar.Prepare(member, appearance, _style, _mode);

        internal void Receive(CampusAvatar.Prepared? prepared)
        {
            Prepared = prepared;
            Finished = true;
        }
    }
}