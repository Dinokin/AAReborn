using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int FollowRoomGenderExemptionTrait = 28;
    private const int ResumedFollowCommandGroup = 11;

    internal bool ExecutePlayerOrder(CampusSocialOutcome outcome)
    {
        int player = _class.PlayerSeat;

        if (outcome.Action is not ((int)CampusAction.FollowMe or (int)CampusAction.GoAway or (int)CampusAction.MeetLater) || (outcome.Action == (int)CampusAction.FollowMe && outcome.InitiatorSeat != player))
            return false;

        if (outcome.Action == (int)CampusAction.MeetLater || (outcome.Action == (int)CampusAction.GoAway && outcome.InitiatorSeat != player))
            return true;

        int recipientSeat = outcome.RecipientSeat;

        if (!CanStartPlayerActivity(recipientSeat) || _world.Location(recipientSeat) is not { } location)
            return true;

        InterruptForPlayer(recipientSeat);

        if (outcome.Action == (int)CampusAction.FollowMe)
        {
            // The original PC controller owns one follower pointer (+15C).
            foreach (Routine previousFollower in _routines.Values.Where(routine => routine.FollowingPlayer).ToArray())
                Finish(previousFollower);

            // 56FF40 starts the two native chasing timers. Action 49 uses the first.
            var followerPlan = new NpcPlan((int)CampusAction.FollowMe, player, location.Room);

            var follower = new Routine(recipientSeat, followerPlan, true)
            {
                FollowingPlayer = true,
                Stage = RoutineStage.Following,
                LastFollowerRoom = location.Room,
                Until = (ApproachFollowMinimumMilliseconds + _draw() % ApproachFollowDelayChoices) / CampusMillisecondsPerSecond
            };

            _ = _draw();
            _routines[recipientSeat] = follower;

            return true;
        }

        int destination = _world.Routes.DismissalRoom(location.Room);

        if (destination >= 0 && destination != location.Room)
            StartTravel(recipientSeat, (int)CampusAction.GoAway, destination);

        return true;
    }

    private bool StartNpcFollowAgreement(Routine routine)
    {
        if (routine.Plan.Action != (int)CampusAction.FollowMe || routine.Plan.TargetSeat is not { } partner || !TryTargetLocation(partner, out CampusActorLocation partnerLocation))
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

            _routines[actor] = new Routine(actor, new NpcPlan((int)CampusAction.FollowMe, target, room), false)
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
        Routine leader = _routines[gathering.Initiator];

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
            OrdinaryGroup = ResumedFollowCommandGroup
        };

        StartPlanRoutine(gathering.Initiator, gathering.DestinationRoom, plan);
    }

    internal int? SelectFollowResponseRoom(int actor, int currentRoom)
    {
        bool allowPrivate = _social.HasTrait(actor, FollowRoomGenderExemptionTrait);

        return _planner.SelectFollowResponseRoom(currentRoom, _class.Roster[actor].Gender, allowPrivate, RoomOccupants);
    }
}