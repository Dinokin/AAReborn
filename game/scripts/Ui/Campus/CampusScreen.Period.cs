using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Events;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int MaximumCursorHue = 240;

    internal bool CountsPlaytime => RoomAvailable && (Visible || HasActiveEncounter) && CanProcess() && !_map.Visible && _groupSubject is null;
    private bool TimedPeriod => _simulation.PeriodTiming.Timed;

    internal int? CursorHue
    {
        get
        {
            if (!CampusSchedule.IsFreeTime(Period) || _map.Visible)
                return null;

            double remaining = _periodClock.RemainingFraction(_simulation.PeriodTiming);

            // 4E6F90/4E70A0 convert remaining capacity/time into integer HSV degrees, blue to red.
            return (int)(MaximumCursorHue * Math.Clamp(remaining, 0, 1));
        }
    }

    internal bool CanSaveSnapshot() =>
        // DEVIATION: AAU can save during period changes; AAReborn waits for the campus controls. Reason: resume a playable state.
        IsVisibleInTree() && CanProcess() && ReadControlAvailability() is { RoomReady: true, Locks: CampusControlLock.None } && _world.PlayerLocation.Room == _room.PresentedRoom && !RoomProjectionPending && !_terminalRequestPending && _clubPicker is null && _clothesSelector is null && _activityPresentation is null && _simulation.CanSaveSnapshot;

    private void StartPeriod(CampusPeriod period)
    {
        if (GameSession.Instance.StartCampusPeriod(_periodClock, period, _world))
            PeriodStarted?.Invoke(period);
    }

    private void Advance(bool manual)
    {
        bool forcedTravel = ForcedTravel;
        bool blocked = manual ? !ReadControlAvailability().CanAdvance : _encounterTerminalActive || _terminalRequestPending || _periodTransition is not null || HasActiveEncounter || _goingHome || _map.Visible || _conversation is not null || _groupSubject is not null || (_simulation.PlayerBusy && !forcedTravel);

        if (!CampusEvents.CanAdvance(Period, manual, blocked))
            return;

        // 564290 case 3 plays UI slot12 before requesting the period change.
        if (manual)
            CueRequested?.Invoke(CampusCue.Open);

        // 447D90 evaluates terminal events before the ordinary period request.
        if (TryBeginCalendarEnding())
            return;

        // 566490 requests expiry; 447E50 holds the transition while the controller is occupied.
        if (forcedTravel)
        {
            Travel.DeferAdvance(manual);

            return;
        }

        Travel.ClearAdvanceRequest();
        BeginPeriodTransition();
    }

    private void AdvancePeriodCore()
    {
        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        CampusPeriod nextPeriod = _events.PreparedPeriod ?? _simulation.NextRequestedPeriod();

        if (nextPeriod == CampusPeriod.Home)
        {
            if (!_events.Prepared)
                PreparePeriodState(nextPeriod);

            _goingHome = true;
            RefreshHud();
            HomeRequested?.Invoke();

            return;
        }

        if (!_events.Prepared)
        {
            using PeriodRoomEntry? entry = PreparePeriodRoom(nextPeriod);

            if (entry is null)
            {
                RefreshHud();

                return;
            }

            PreparePeriodState(nextPeriod);
            ApplyPeriodRoom(nextPeriod, entry);
        }

        _periodClock.ClearSkipClass();
        StartPeriod(nextPeriod);
        RefreshHud();
    }

    private void PreparePeriodState(CampusPeriod nextPeriod, bool retainAutomaticDate = false)
    {
        _simulation.PreparePeriod(nextPeriod, retainAutomaticDate);
    }

    private void SetPeriodAppearance(CampusPeriod period)
    {
        _world.SetPeriod(period);

        if (_avatar is { } avatar)
        {
            bool carryingBag = _world.SchoolDay.CarryingBag(_details.PlayerSeat);
            avatar.SetCarryingBag(carryingBag);
        }
    }

    private void ApplyPeriodRoom(CampusPeriod nextPeriod, PeriodRoomEntry entry)
    {
        SetPeriodAppearance(nextPeriod);
        bool deferRoomChange = GameSession.Instance.CollectScheduledRoomChanges(nextPeriod);

        if (entry.Station is { } station)
        {
            station.Attach();
            FinishRoomEntry((int)CampusRoom.Station, null, deferRoomChange: deferRoomChange);
        }
        else if (CampusSchedule.ActivityRoomId(nextPeriod, _details, _player) is { } activityRoom && activityRoom != _currentRoom)
        {
            if (!ShowRoom(activityRoom, deferRoomChange: deferRoomChange))
                ShowNotice("The original activity room could not be loaded.");
        }
        else if (nextPeriod == CampusPeriod.Evening)
        {
            ShowRoom(_currentRoom, true);
        }

        GameSession.Instance.PlaceCampusPeriod(_world, _autonomy, nextPeriod, entry.Station is not null);
        _actor.Transform = _world.PlayerLocation.Pose;
        ShowClassmates();
        _autonomy?.RefreshAutoPlayerPose();
    }

    private PeriodRoomEntry? PreparePeriodRoom(CampusPeriod period)
    {
        if (!CampusSchedule.RequiresSundayStation(_details.Weekday, period))
            return new PeriodRoomEntry(null);

        if (_room.PrepareRoomForEntry((int)CampusRoom.Station, true) is { } station)
            return new PeriodRoomEntry(station);

        ShowNotice("The original station could not be loaded.");

        return null;
    }

    private sealed record PeriodRoomEntry(CampusRoomView.PreparedRoomEntry? Station) : IDisposable
    {
        public void Dispose()
        {
            Station?.Dispose();
        }
    }
}