namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int FirstNativeInterruptionAction = (int)CampusAction.ContestConversation;
    private const int LastNativeInterruptionAction = (int)CampusAction.JoinThreeCharacterEncounter;
    internal bool AutoPlayerActive
    {
        get; private set;
    }
    internal bool ManualPlayerFollowingActivity
    {
        get
        {
            return _routines.TryGetValue(_class.PlayerSeat, out var routine) && routine.Gathering is { ManualPlayerFollowsInitiator: true };
        }
    }

    internal bool AutoPlayerFinishedDay
    {
        get
        {
            if (!AutoPlayerActive || _world.Location(_class.PlayerSeat) is not { } location ||
                location.Room is not (AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom))
            {
                return false;
            }
            // 55EBE0 requires both the commanded destination and current room to
            // be home, with action -1 or27. Temporary home-study visits do not end school.
            if (_routines.TryGetValue(_class.PlayerSeat, out var routine))
            {
                return routine.Plan.Room is AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom && routine.Plan.Action is (int)CampusAction.None or (int)CampusAction.GoHome;
            }

            return !_gatherings.Any(
                gathering => gathering.Includes(_class.PlayerSeat) && gathering.ActionId != (int)CampusAction.GoHome);
        }
    }

    private bool IsManualPlayer(int seat)
    {
        return seat == _class.PlayerSeat && !AutoPlayerActive;
    }

    private bool HasManualPlayer(Gathering gathering)
    {
        return gathering.Includes(_class.PlayerSeat) &&
            (gathering.ActionId == (int)CampusAction.SpecialDoorEncounter ? gathering.ManualSpecialDoorTrip : !AutoPlayerActive);
    }

    // 55BA10 dispatches the auto PC through 56E430/56E210 in the same shuffled
    // roster pass as everybody else. There is no separate player planner.
    internal void SyncAutoPlayer(bool enabled)
    {
        if (enabled && !AutoPlayerActive && _gatherings.Any(HasManualPlayer))
            CancelPlayerActivity();

        if (!enabled && AutoPlayerActive)
            ClearIdleGreetingPose(_class.PlayerSeat);

        AutoPlayerActive = enabled && _class.Roster.ContainsKey(_class.PlayerSeat);
        if (_world.HasAutoPlayer)
        {
            if (!AutoPlayerActive && !HasInFlightAutoPlayerAction(_class.PlayerSeat))
                _world.SetAutoPlayer(false, _callbacks.PlayerLocation());
        }
        else if (AutoPlayerActive)
        {
            _world.SetAutoPlayer(true, _callbacks.PlayerLocation());
            _ready.TryAdd(_class.PlayerSeat, _clock);
        }
    }

    private bool HasInFlightAutoPlayerAction(int player)
    {
        foreach (var routine in _routines.Values)
        {
            if (routine.Seat == player || !routine.FollowingPlayer && !IsOrdinaryLink(routine) && (routine.Plan.TargetSeat == player ||
                routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == player))
                return true;
        }

        foreach (var gathering in _gatherings)
        {
            if (gathering.Includes(player))
                return true;
        }

        return _encounterParticipants.Contains(player);
    }

    internal void RefreshAutoPlayerPose()
    {
        if (!_world.HasAutoPlayer)
        {
            return;
        }

        var location = _callbacks.PlayerLocation();
        _world.Move(_class.PlayerSeat, location.Room, location.Pose);
    }

    internal void TakeManualPlayerControl()
    {
        if (AutoPlayerActive || !_world.HasAutoPlayer)
        {
            return;
        }

        CancelPlayerActivity();
        int player = _class.PlayerSeat;
        // A Follow Me order belongs to the companion, so ordinary movement and
        // handing back a retained auto task must leave that order running.
        foreach (var routine in _routines.Values.ToArray())
        {
            if (routine.Seat == player || !routine.FollowingPlayer && !IsOrdinaryLink(routine) && (routine.Plan.TargetSeat == player ||
                routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == player))
            {
                if (!TryCancelPublicConversationReaction(routine))
                {
                    Finish(routine);
                }
            }
        }

        SyncAutoPlayer(false);
    }
}
