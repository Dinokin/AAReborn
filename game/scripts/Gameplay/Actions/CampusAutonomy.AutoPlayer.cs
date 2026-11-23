using Godot;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int FirstNativeInterruptionAction = (int)CampusAction.ContestConversation;
    private const int LastNativeInterruptionAction = (int)CampusAction.JoinThreeCharacterEncounter;
    internal bool AutoPlayerActive
    {
        get; private set;
    }
    internal bool AutoPlayerControlled
    {
        get
        {
            return _world.HasAutoPlayer;
        }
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
        if (enabled && !AutoPlayerActive && _gatherings.Any(gathering => gathering.ManualPlayerFollowsInitiator || gathering.ManualSpecialDoorTrip || gathering.ActionId == (int)CampusAction.FollowMe))
            CancelPlayerActivity();

        AutoPlayerActive = enabled && _class.Roster.ContainsKey(_class.PlayerSeat);
        int player = _class.PlayerSeat;
        bool inFlight = _routines.Values.Any(
            routine => routine.Seat == player ||
                !routine.FollowingPlayer && !IsOrdinaryLink(routine) && (routine.Plan.TargetSeat == player ||
                    routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == player)) ||
            _gatherings.Any(
                gathering => gathering.Includes(player)) || _encounterParticipants.Contains(player);
        var location = _callbacks.PlayerLocation();
        if (AutoPlayerActive || _world.HasAutoPlayer && inFlight)
        {
            if (!_world.HasAutoPlayer)
            {
                _world.SetAutoPlayer(true, location);
                _ready.TryAdd(player, _clock);
            }
        }
        else if (_world.HasAutoPlayer)
        {
            _world.SetAutoPlayer(false, location);
        }
    }

    // Period placement is owned by the campus screen; copy that placement back
    // into the shared controller rather than retaining a pre-transition pose.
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
