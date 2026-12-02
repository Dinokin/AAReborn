using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int LastFollowerTimeoutPausedRoom = 60;
    private const float FollowerCatchupMovementRate = 10;
    private const int ResumedFollowCommandGroup = 11;

    internal bool ExecutePlayerOrder(CampusSocialOutcome outcome)
    {
        int player = _class.PlayerSeat;
        if (outcome.Action is not ((int)CampusAction.FollowMe or (int)CampusAction.GoAway or (int)CampusAction.MeetLater) ||
            outcome.Action == (int)CampusAction.FollowMe && outcome.InitiatorSeat != player)
        {
            return false;
        }

        if (outcome.Action == (int)CampusAction.MeetLater ||
            outcome.Action == (int)CampusAction.GoAway && outcome.InitiatorSeat != player)
        {
            return true;
        }

        int recipientSeat = outcome.RecipientSeat;
        if (!CanStartPlayerActivity(recipientSeat) || _world.Location(recipientSeat) is not { } location)
        {
            return true;
        }

        InterruptForPlayer(recipientSeat);
        if (outcome.Action == (int)CampusAction.FollowMe)
        {
            // The original PC controller owns one follower pointer (+15C).
            foreach (var previousFollower in _routines.Values.Where(
                routine => routine.FollowingPlayer).ToArray())
            {
                Finish(previousFollower);
            }
            // 56FF40 starts the two native chasing timers. Action 49 uses the first.
            var followerPlan = new NpcPlan((int)CampusAction.FollowMe, player, location.Room);
            var follower = new Routine(recipientSeat, followerPlan, running: true)
            {
                FollowingPlayer = true,
                Stage = RoutineStage.Following,
                LastFollowerRoom = location.Room,
                Until = (ApproachFollowMinimumMilliseconds + _draw() % ApproachFollowDelayChoices) / CampusMillisecondsPerSecond,
            };
            _ = _draw();
            _routines[recipientSeat] = follower;

            return true;
        }
        int destination = _world.Routes.DismissalRoom(location.Room);
        if (destination >= 0 && destination != location.Room)
        {
            StartTravel(recipientSeat, (int)CampusAction.GoAway, destination);
        }

        return true;
    }

    internal void FollowPlayerToStationExit(int companionSeat, int actionId)
    {
        if (_world.Location(companionSeat) is not { } location || location.Room != (int)CampusRoom.Station)
        {
            return;
        }

        var plan = new NpcPlan(actionId, _class.PlayerSeat, (int)CampusRoom.Station);
        _routines[companionSeat] = new Routine(companionSeat, plan, running: true)
        {
            TravelOnly = true,
            Stage = RoutineStage.Following,
        };
    }

    internal void ReleaseStationDeparture(StationDeparture departure)
    {
        if (departure.Initiator != _class.PlayerSeat)
            return;

        foreach (int seat in departure.Participants)
        {
            if (_routines.TryGetValue(seat, out var routine) &&
                routine is { TravelOnly: true, Gathering: null, Plan.Room: (int)CampusRoom.Station } &&
                routine.Plan.Action == departure.ActionId && routine.Plan.TargetSeat == departure.Initiator)
                Finish(routine);
        }
    }

    private bool StartNpcFollowAgreement(Routine routine)
    {
        if (routine.Plan.Action != (int)CampusAction.FollowMe || routine.Plan.TargetSeat is not { } partner ||
            !TryTargetLocation(partner, out var partnerLocation))
            return false;

        // 5ACBF0 uses the initiator's planned room when the accepted offer creates a trip.
        if (routine.Plan.OrderRoom is { } destination)
        {
            StartGathering(new Gathering(routine.Plan.Action, routine.Seat, destination, [partner], null)
            {
                DeferredFollowCommand = routine.Plan.DisplacedCommand
            });

            return true;
        }

        // 439510 leaves reciprocal follow links when there is no assigned trip.
        StartTracking(routine.Seat, partner, partnerLocation.Room);
        StartTracking(partner, routine.Seat, partnerLocation.Room);

        return true;

        void StartTracking(int actor, int target, int room)
        {
            _ = _draw();
            _ = _draw();
            _routines[actor] = new Routine(actor, new NpcPlan((int)CampusAction.FollowMe, target, room), running: false)
            {
                TravelOnly = true,
                Stage = RoutineStage.Following
            };
        }
    }

    private bool ContinueFollowRoomWalk(Gathering gathering)
    {
        if (gathering.FollowRoomWalkStarted)
            return true;

        // 5ABA70/5ACFD0 wait for the initiator's local movement after both actors enter the room.
        gathering.FollowRoomWalkStarted = true;
        var leader = _routines[gathering.Initiator];
        if (_world.Location(leader.Seat) is not { } location || !PrepareLocalLeg(leader, location.Room, location.Pose.Origin))
            return true;

        _routines[gathering.Invitees[0]].Stage = RoutineStage.Following;

        return false;
    }

    private void ResumeFollowCommand(Gathering gathering, CampusDeferredCommand command)
    {
        if (command.AboutSeat is { } subject && !_class.Roster.ContainsKey(subject))
            return;

        // 5ABA70 restores the action and subject with group 11 after the pair arrives.
        var plan = new NpcPlan(command.Action, gathering.Invitees[0], gathering.DestinationRoom, command.AboutSeat)
        {
            OrdinaryGroup = ResumedFollowCommandGroup,
        };
        StartPlanRoutine(gathering.Initiator, gathering.DestinationRoom, plan);
    }

    internal void CheckFollowerDestination(int destination)
    {
        if (PlayerFollower is not { } seat || !CampusIntrusionReactionRules.WrongGenderRoom(destination, _class.Roster[seat].Gender))
            return;

        // 4BA310 and 565750 evaluate the follower after accepting the player's route.
        var outcome = _social.ResolveConflict((int)CampusAction.FollowMe, _class.PlayerSeat, seat, draw: _draw,
            initiatorDestination: destination, destinationUnoccupied: RoomOccupants(destination) == 0);
        if (outcome?.Response == (int)CampusResponse.Accepted)
            return;

        EndPlayerFollowing(seat);
        if (_world.Location(seat) is { } follower && follower.Room == _callbacks.PlayerLocation().Room)
            PlayPublicVoiceCue(seat, follower.Room, CampusLowTalk.PublicVoiceCue.FollowTimeout);
    }

    private bool StartTravel(int travelerSeat, int travelActionId, int destination)
    {
        var plan = new NpcPlan(travelActionId, null, destination);
        var routine = new Routine(travelerSeat, plan, running: false)
        {
            TravelOnly = true,
        };
        if (!PrepareLeg(routine))
        {
            return false;
        }
        _routines[travelerSeat] = routine;

        return true;
    }

    private void InterruptForPlayer(int interruptedSeat)
    {
        foreach (var routine in _routines.Values.ToArray())
        {
            if (routine.Seat == interruptedSeat || !IsOrdinaryLink(routine) && (routine.Plan.TargetSeat == interruptedSeat ||
                routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == interruptedSeat))
            {
                Finish(routine);
            }
        }
    }

    private bool UpdateFollower(Routine routine)
    {
        if (_world.Location(routine.Seat) is not { } follower)
        {
            EndMovement(routine);

            return true;
        }

        if (routine.FollowingPlayer && UpdatePlayerFollowTimeout(routine, follower.Room))
            return true;

        int leaderSeat = routine.Plan.TargetSeat!.Value;
        if (routine.Plan.Action == (int)CampusAction.FollowMe && routine.Gathering is null && !routine.FollowingPlayer)
        {
            if (!TryTargetLocation(leaderSeat, out _))
            {
                Finish(routine);

                return true;
            }

            // 570170 processes the doorway transition before the Follow Me link.
            return routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry);
        }

        if (routine.FollowsActivityLeader && routine.Gathering is { } gathering && follower.Room == routine.Plan.Room &&
            !UsesNpcPairStationExit(gathering) &&
            routine.Stage is RoutineStage.Approach or RoutineStage.Following &&
            (IsManualPlayer(leaderSeat) ? _callbacks.PlayerArrived(follower.Room) :
                _routines.TryGetValue(leaderSeat, out var leaderRoutine) && leaderRoutine.Gathering == gathering && leaderRoutine.Stage == RoutineStage.Gathering))
        {
            // 5709C0 keeps closing distance to a stationary target outside the matching range.
            if (UsesActivityRoomPlacement(gathering) && routine.Points.Count > 0 && TryTargetLocation(leaderSeat, out var stationaryLeader) &&
                follower.Pose.Origin.DistanceTo(stationaryLeader.Pose.Origin) > FollowMaximumMatchingDistance)
                return false;

            routine.Points.Clear();
            WaitAtDestination(routine);

            return true;
        }

        if (routine.Stage != RoutineStage.Following)
            return false;

        if (TryTargetLocation(leaderSeat, out var leader) &&
            (follower.Room != leader.Room || FlatDistance(follower.Pose.Origin, leader.Pose.Origin) > FollowMaximumMatchingDistance))
            PrepareLeg(routine);

        return true;
    }

    private bool UpdatePlayerFollowTimeout(Routine routine, int followerRoom)
    {
        if (!IsManualPlayer(_class.PlayerSeat) || _doorFollower == routine.Seat)
            return false;

        // 570170 tracks the follower's room and adds only the active controller frame.
        if (routine.LastFollowerRoom != followerRoom)
        {
            routine.LastFollowerRoom = followerRoom;
            routine.FollowElapsed = 0;
        }
        else if (followerRoom is < PublicActivityRoomLimit or > LastFollowerTimeoutPausedRoom)
        {
            routine.FollowElapsed += _publicContactFrameMilliseconds / CampusMillisecondsPerSecond;
        }

        if (routine.FollowElapsed < routine.Until)
            return false;

        if (followerRoom == _callbacks.PlayerLocation().Room)
            PlayPublicVoiceCue(routine.Seat, followerRoom, CampusLowTalk.PublicVoiceCue.FollowTimeout);

        _social.RecordFollowTimeout(routine.Seat, _class.PlayerSeat);
        Finish(routine);

        return true;
    }

    private void AdvanceFollowerMotion(Routine routine)
    {
        if (routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.Following or RoutineStage.Departing) ||
            _world.Location(routine.Seat) is not { } follower ||
            routine.Plan.TargetSeat is not { } leaderSeat || !TryTargetLocation(leaderSeat, out var leader))
        {
            return;
        }

        bool sameRoom = follower.Room == leader.Room;
        float distance = sameRoom ? follower.Pose.Origin.DistanceTo(leader.Pose.Origin) : float.PositiveInfinity;
        if (sameRoom && distance < FollowContactDistance)
        {
            // Reverse-door spawns can remain inside NO_jimen until the authored entry finishes.
            if (routine.Stage == RoutineStage.RoomEntry)
            {
                routine.MotionPending = routine.Points.Count > 0;
            }
            else
            {
                routine.Points.Clear();
                routine.MotionPending = false;
                routine.Stage = RoutineStage.Following;
            }
            routine.MotionAdvanced = true;
            float animationRate = _world.ControllerMotion(routine.Seat).Rate;
            _world.SetMotion(routine.Seat, new(false)
            {
                Action = routine.MotionActionId,
                Partner = leaderSeat,
                Rate = animationRate
            });

            return;
        }
        if (routine.Stage is RoutineStage.Following or RoutineStage.Approach)
        {
            routine.Points.Clear();
            if (!PrepareLeg(routine))
            {
                StopRouteMotion(routine);

                return;
            }
        }

        float speed;
        if (sameRoom && distance is >= FollowContactDistance and <= FollowMaximumMatchingDistance)
        {
            var motion = IsManualPlayer(leaderSeat) ? _world.PlayerTravel.ManualMotion : _world.ControllerMotion(leaderSeat);
            routine.Running = motion.Running;
            routine.AnimationRate = motion.Rate;
            speed = motion.Walking ? _world.MovementSpeed(_class.Roster[leaderSeat], motion.Running, motion.Rate) : 0;
            _world.SetMotion(routine.Seat, new(motion.Walking, motion.Running)
            {
                Action = routine.MotionActionId,
                Partner = leaderSeat,
                Rate = motion.Rate
            });
        }
        else
        {
            routine.Running = true;
            routine.AnimationRate = AnimationRate(routine);
            var member = _class.Roster[routine.Seat];
            speed = _world.MovementSpeed(member, routine.Running, FollowerCatchupMovementRate);
            float animationRate = routine.AnimationRate * MovementScaleFor(routine.Seat);
            _world.SetMotion(routine.Seat, new(true, routine.Running)
            {
                Action = routine.MotionActionId,
                Partner = leaderSeat,
                Rate = animationRate
            });
        }

        // 5709C0 copies the leader's physical rate or supplies gait*10;
        // the NPC animation-speed setting must not multiply either again.
        float elapsed = (float)(_publicContactFrameMilliseconds / CampusMillisecondsPerSecond);
        float movementDistance = elapsed * speed;
        routine.MotionPending = Move(
            routine,
            follower.Room,
            follower.Pose,
            movementDistance);
        routine.MotionAdvanced = true;
    }
}
