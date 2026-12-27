using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const float FollowerCatchupMovementRate = 10;

    internal int? PlayerFollower
    {
        get { return _routines.Values.FirstOrDefault(routine => routine.FollowingPlayer)?.Seat; }
    }

    internal void EndPlayerFollowing(int seat)
    {
        if (_doorFollower == seat)
            _doorFollower = null;

        if (_routines.TryGetValue(seat, out Routine? routine) && routine.FollowingPlayer)
            Finish(routine);
    }

    internal void CheckFollowerDestination(int destination)
    {
        if (PlayerFollower is not { } seat || !CampusRoomRules.WrongGenderRoom(destination, _class.Roster[seat].Gender))
            return;

        // 4BA310 and 565750 evaluate the follower after accepting the player's route.
        CampusSocialOutcome? outcome = _social.ResolveConflict((int)CampusAction.FollowMe, _class.PlayerSeat, seat, draw: _draw, initiatorDestination: destination, destinationUnoccupied: RoomOccupants(destination) == 0);

        if (outcome?.Response == (int)CampusResponse.Accepted)
            return;

        EndPlayerFollowing(seat);

        if (_world.Location(seat) is { } follower && follower.Room == _callbacks.PlayerLocation().Room)
            PlayPublicVoiceCue(seat, follower.Room, CampusLowTalk.PublicVoiceCue.FollowTimeout);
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

        if (routine.FollowsActivityLeader && routine.Gathering is { } gathering && follower.Room == routine.Plan.Room && !UsesNpcPairStationExit(gathering) && routine.Stage is RoutineStage.Approach or RoutineStage.Following && (IsManualPlayer(leaderSeat) ? _callbacks.PlayerArrived(follower.Room) : _routines.TryGetValue(leaderSeat, out Routine? leaderRoutine) && leaderRoutine.Gathering == gathering && leaderRoutine.Stage == RoutineStage.Gathering))
        {
            // 5709C0 keeps closing distance to a stationary target outside the matching range.
            if (UsesActivityRoomPlacement(gathering) && routine.Points.Count > 0 && TryTargetLocation(leaderSeat, out CampusActorLocation stationaryLeader) && follower.Pose.Origin.DistanceTo(stationaryLeader.Pose.Origin) > FollowMaximumMatchingDistance)
                return false;

            routine.Points.Clear();
            WaitAtDestination(routine);

            return true;
        }

        if (routine.Stage != RoutineStage.Following)
            return false;

        if (TryTargetLocation(leaderSeat, out CampusActorLocation leader) && (follower.Room != leader.Room || FlatDistance(follower.Pose.Origin, leader.Pose.Origin) > FollowMaximumMatchingDistance))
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
        else if (!CampusRoomId.IsPrivateRoom(followerRoom))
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
        if (routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.Following or RoutineStage.Departing) || _world.Location(routine.Seat) is not { } follower || routine.Plan.TargetSeat is not { } leaderSeat || !TryTargetLocation(leaderSeat, out CampusActorLocation leader))
            return;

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

            _world.SetMotion(routine.Seat, new CampusActorMotion(false)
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
            CampusControllerMotion motion = IsManualPlayer(leaderSeat) ? _world.PlayerTravel.ManualMotion : _world.ControllerMotion(leaderSeat);
            routine.Running = motion.Running;
            routine.AnimationRate = motion.Rate;
            speed = motion.Walking ? _world.MovementSpeed(_class.Roster[leaderSeat], motion.Running, motion.Rate) : 0;

            _world.SetMotion(routine.Seat, new CampusActorMotion(motion.Walking, motion.Running)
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
            RosterMember member = _class.Roster[routine.Seat];
            speed = _world.MovementSpeed(member, routine.Running, FollowerCatchupMovementRate);
            float animationRate = routine.AnimationRate * MovementScaleFor(routine.Seat);

            _world.SetMotion(routine.Seat, new CampusActorMotion(true, routine.Running)
            {
                Action = routine.MotionActionId,
                Partner = leaderSeat,
                Rate = animationRate
            });
        }

        // 5709C0 copies the leader's physical rate or supplies gait*10;
        // the NPC animation-speed setting must not multiply either again.
        var elapsed = (float)(_publicContactFrameMilliseconds / CampusMillisecondsPerSecond);
        float movementDistance = elapsed * speed;
        routine.MotionPending = Move(routine, follower.Room, follower.Pose, movementDistance);
        routine.MotionAdvanced = true;
    }
}