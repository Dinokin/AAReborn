using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal enum CampusRouteAction
{
    Moving,
    Stop,
    Replan,
    Approach,
    Contact,
    Clothes,
    ClubDesk,
    SpecialDoor,
    Station,
    Statue,
    Crossing,
    NextLeg,
    WalkInside,
    Idle
}

internal readonly record struct CampusRouteResult(CampusRouteAction Action, int Seat = -1, Vector3 Target = default)
{
    internal float ArrivalYaw { get; init; }
    internal bool CheckActivityArrival { get; init; }
    internal CampusRoomCrossing? Crossing { get; init; }
    internal StationDeparture? Departure { get; init; }
}

internal enum CampusPursuitStatus
{
    Unavailable,
    Withdrawn,
    Unreachable,
    Ready
}

internal readonly record struct CampusPursuitPlan(CampusPursuitStatus Status, Vector3 Target = default, IReadOnlyList<int>? Route = null);

internal enum CampusApproach
{
    Wait,
    Unreachable,
    Arrived,
    Walking
}

internal sealed partial class CampusSimulation
{
    private bool _walkingGroupOutingExit;
    private CampusPlayerTravel Travel => World.PlayerTravel;

    internal bool ForcedTravel => World?.PlayerTravel.DismissalDestination is not null || World?.PlayerTravel.ActivityDestination is not null || Activities.Departure is not null || _walkingGroupOutingExit || Autonomy?.ManualPlayerFollowingActivity == true;

    internal void StartPlayerActivity(CampusSocialOutcome outcome, Func<int, bool> queueRoomRoute, Action stopWalking)
    {
        int room = World.PlayerLocation.Room;

        if (CampusPlayerTravel.HandlesDismissal(outcome, Details.PlayerSeat))
        {
            if (Travel.DismissalRoom(outcome, room) is { } destination)
            {
                Autonomy?.TakeManualPlayerControl();
                Travel.StartDismissal(destination, queueRoomRoute);
            }

            return;
        }

        if (Autonomy is not { } autonomy || autonomy.ExecutePlayerOrder(outcome) || autonomy.PlanManualPlayerActivity(outcome, room, GameSession.EffectiveAutoPlayer) is not { } route || (!route.FollowsInitiator && route.Destination != room && !queueRoomRoute(route.Destination)))
            return;

        Activities.RememberActivity(outcome);

        if (route.FollowsInitiator)
            stopWalking();
        else if (route.Destination != room)
            Travel.SetActivityDestination(route.Destination, route.WalkInside);

        PlayerBusy = true;
        autonomy.StartPlayerActivity(outcome, route.Destination);
    }

    internal void StartFollowingNpc(CampusSocialOutcome outcome, CampusDeferredCommand? displacedCommand, Action stopWalking)
    {
        if (Autonomy is not { } autonomy || GameSession.EffectiveAutoPlayer || !autonomy.CanStartPlayerActivity(outcome.InitiatorSeat) || autonomy.SelectFollowResponseRoom(outcome.InitiatorSeat, World.PlayerLocation.Room) is not { } destination)
            return;

        // Automatic tasks must release the player before the guided trip reserves them.
        autonomy.TakeManualPlayerControl();
        stopWalking();
        PlayerBusy = true;
        autonomy.StartPlayerActivity(outcome, destination, displacedCommand);
    }

    internal bool CanTrack(int seat, int room) => seat != Details.PlayerSeat && !CampusRoomId.IsPrivateRoom(room);

    private CampusActorLocation? PursuitTarget(int seat)
    {
        if (World.Location(seat) is not { } location || (GroupEncounterApproach?.RecipientSeat != seat && CampusRoomId.IsPrivateRoom(location.Room)))
            return null;

        return location;
    }

    internal CampusPursuitPlan PlanPursuit(int seat)
    {
        if (PursuitTarget(seat) is not { } target)
            return new CampusPursuitPlan(CampusPursuitStatus.Unavailable);

        if (Autonomy?.IsLunchWithdrawn(seat) == true)
        {
            Autonomy.TakeManualPlayerControl();

            return new CampusPursuitPlan(CampusPursuitStatus.Withdrawn);
        }

        int room = World.PlayerLocation.Room;
        IReadOnlyList<int>? route = target.Room == room ? null : Travel.PlanRoute(room, target.Room);

        if (target.Room != room && route is null)
            return new CampusPursuitPlan(CampusPursuitStatus.Unreachable);

        Autonomy?.TakeManualPlayerControl();

        return new CampusPursuitPlan(CampusPursuitStatus.Ready, target.Pose.Origin, route);
    }

    internal CampusApproach ApproachClassmate(Vector3 target)
    {
        CampusActorLocation player = World.PlayerLocation;
        Vector3[] path = World.Routes.PathToClassmate(player.Room, player.Pose.Origin, target);

        if (path.Length == 0)
        {
            if (Travel.PursuitSeat is not { } seat || Autonomy?.IsChangingRooms(seat) != true)
                return CampusApproach.Unreachable;

            Travel.ClearWaypoints();
            Travel.BeginApproach(target);
            Travel.SetRunning(false);

            return CampusApproach.Wait;
        }

        Travel.BeginApproach(target);

        if (CampusPlayerTravel.WithinApproachDistance(player.Pose.Origin, target))
            return CampusApproach.Arrived;

        Travel.QueueWaypoints(path);

        return CampusApproach.Walking;
    }

    internal CampusRouteResult RefreshPursuit(double delta)
    {
        // Finish the last doorway segment before automatically rerouting. Manual input can replace it.
        if (Travel.PursuitSeat is not { } seat)
            return default;

        if (PursuitTarget(seat) is not { } target)
            return new CampusRouteResult(CampusRouteAction.Stop);

        return Travel.RefreshPursuit(delta, World.PlayerLocation, target) switch
        {
            CampusPursuitUpdate.None => default,
            CampusPursuitUpdate.Arrive => new CampusRouteResult(CampusRouteAction.Contact, seat, target.Pose.Origin),
            CampusPursuitUpdate.Replan => new CampusRouteResult(CampusRouteAction.Replan, seat),
            CampusPursuitUpdate.Approach => new CampusRouteResult(CampusRouteAction.Approach, seat, target.Pose.Origin),
            _ => throw new InvalidOperationException("Unknown campus pursuit update.")
        };
    }

    internal int? FinishApproach(Vector3 target)
    {
        Vector3 facing = target - World.PlayerLocation.Pose.Origin;

        // DEVIATION: original AAReborn changed only the approach model's yaw. Gameplay now commits the facing. Reason: subsequent actions read the gameplay pose.
        if (facing.X != 0 || facing.Z != 0)
            World.FacePlayer(Mathf.Atan2(facing.X, facing.Z));

        Travel.SetRunning(false);

        return Travel.FinishPursuit();
    }

    internal void WalkToHotspot(CampusRouteAction arrival, CampusAnchorPath path)
    {
        switch (arrival)
        {
            case CampusRouteAction.Clothes:
                ClothesArrival = path.Pose;

                break;
            case CampusRouteAction.ClubDesk:
                ClubDeskArrival = path.Pose;

                break;
            case CampusRouteAction.Statue:
                StatueArrival = path.Pose;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(arrival));
        }

        Travel.QueueWaypoints(path.Points);
    }

    internal void StopTravel()
    {
        if (Autonomy?.CancelDoorTrip() == true)
            PlayerBusy = false;

        Travel.ActivityDestination = null;
        _walkingGroupOutingExit = false;

        if (Activities.TakeDeparture() is { } departure)
        {
            Autonomy?.ReleaseStationDeparture(departure);
            PlayerBusy = false;
        }

        StopRoute();
    }

    private void StopRoute()
    {
        ClothesArrival = null;
        ClubDeskArrival = null;
        StatueArrival = null;
        Travel.Stop();
    }

    internal bool ContinueGroupStationExit(int venue)
    {
        if (!Travel.Arrived(World.PlayerLocation.Room, (int)CampusRoom.Station))
            return false;

        if (_walkingGroupOutingExit)
            return true;

        IReadOnlyList<Vector3> path = World.Routes.PathToStationExit(World.PlayerLocation.Pose.Origin, venue, CampusWorld.GroupOutingStationExitVariant);

        if (path.Count != 0)
        {
            _walkingGroupOutingExit = true;
            Travel.QueueWaypoints(path);
        }

        return false;
    }

    internal CampusRouteResult AdvanceTravel(double delta, RosterMember player, Func<int, bool> waitForRoom)
    {
        float distance = (float)delta * World.MovementSpeed(player, true, Travel.ManualMotion.Rate);
        Travel.RecheckPath(World.PlayerLocation);

        while (Travel.Step(World.PlayerLocation, distance) is { } step)
        {
            if (step.Yaw is { } yaw)
                World.FacePlayer(yaw);

            CampusActorLocation location = World.PlayerLocation;

            if (Travel.Approaching && Travel.PursuitSeat is { } seat && World.Location(seat) is { } target && target.Room == location.Room && CampusPlayerTravel.ApproachContact(location.Pose.Origin, step.Position, target.Pose.Origin) is { } contact)
            {
                World.SetPlayerPose(new Transform3D(location.Pose.Basis, contact));

                return new CampusRouteResult(CampusRouteAction.Contact, seat, target.Pose.Origin);
            }

            World.SetPlayerPose(new Transform3D(location.Pose.Basis, step.Position));

            if (step.RemainingDistance is not { } remaining)
                return default;

            // DEVIATION: original AAReborn loaded missing room art and avatars on the crossing frame. Wait at the door so the campus keeps ticking during cold reads.
            if (Travel.FinalDoorwaySegment && Travel.NextRoom is { } destination && waitForRoom(destination))
                return default;

            distance = remaining;
            Travel.CompleteWaypoint();
        }

        bool arrived = Travel.TakeArrival();

        if (ClothesArrival is { } clothes)
        {
            ClothesArrival = null;

            return new CampusRouteResult(CampusRouteAction.Clothes)
            {
                ArrivalYaw = Mathf.Atan2(clothes.Basis.Z.X, clothes.Basis.Z.Z)
            };
        }

        if (ClubDeskArrival is { } clubDesk)
        {
            ClubDeskArrival = null;

            return new CampusRouteResult(CampusRouteAction.ClubDesk)
            {
                ArrivalYaw = Mathf.Atan2(clubDesk.Basis.Z.X, clubDesk.Basis.Z.Z)
            };
        }

        if (Autonomy?.DoorTrip is not null)
            return new CampusRouteResult(CampusRouteAction.SpecialDoor);

        if (Activities.TakeDeparture() is { } departure)
            return new CampusRouteResult(CampusRouteAction.Station)
            {
                Departure = departure
            };

        if (StatueArrival is { } statue)
        {
            StatueArrival = null;
            World.FacePlayer(Mathf.Atan2(statue.Basis.Z.X, statue.Basis.Z.Z));
            Travel.SetRunning(false);

            return new CampusRouteResult(CampusRouteAction.Statue);
        }

        if (Travel.TakeCrossing() is { } crossing)
            return new CampusRouteResult(CampusRouteAction.Crossing)
            {
                Crossing = crossing
            };

        return ContinueRoute(arrived) with
        {
            CheckActivityArrival = true
        };
    }

    internal CampusRouteResult ContinueRoute(bool arrived)
    {
        if (Travel.QueuedPursuitSeat is { } queued)
            return new CampusRouteResult(CampusRouteAction.Replan, queued);

        if (Travel.PursuitSeat is { } seat)
        {
            if (PursuitTarget(seat) is not { } target)
                return new CampusRouteResult(CampusRouteAction.Stop);

            if (target.Room != World.PlayerLocation.Room)
                return new CampusRouteResult(Travel.DestinationRoom == target.Room ? CampusRouteAction.NextLeg : CampusRouteAction.Replan, seat);

            if (Travel.Approaching)
                return new CampusRouteResult(CampusRouteAction.Contact, seat, target.Pose.Origin);

            Travel.ClearRoute();

            return new CampusRouteResult(CampusRouteAction.Approach, seat, target.Pose.Origin);
        }

        if (Travel.HasRoute)
            return new CampusRouteResult(CampusRouteAction.NextLeg);

        return new CampusRouteResult(arrived ? CampusRouteAction.WalkInside : CampusRouteAction.Idle);
    }
}