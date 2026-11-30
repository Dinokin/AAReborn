using Godot;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Characters.Rendering.LowDetail;

namespace AAReborn.Gameplay.Campus;

internal enum CampusPursuitUpdate
{
    None,
    Arrive,
    Replan,
    Approach
}

internal readonly record struct CampusTravelStep(Vector3 Position, float? Yaw, float? RemainingDistance);
internal readonly record struct CampusRoomCrossing(int Destination, string ExitFrame, bool WalkInside);

internal sealed class CampusPlayerTravel(CampusRoomRoutes routes)
{
    private const int PublicNavigationRoomCount = 40;
    internal int? DismissalDestination
    {
        get; private set;
    }

    internal bool StartDismissal(int destination, Func<int, bool> queueRoute)
    {
        if (!queueRoute(destination))
            return false;

        DismissalDestination = destination;

        return true;
    }

    internal bool FinishDismissal()
    {
        if (DismissalDestination is null)
            return false;

        DismissalDestination = null;

        return true;
    }

    internal static bool HandlesDismissal(CampusSocialOutcome outcome, int player)
    {
        return outcome.Action is (int)CampusAction.Insult or (int)CampusAction.GoAway && outcome.RecipientSeat == player && outcome.InitiatorSeat != player;
    }

    internal int? DismissalRoom(CampusSocialOutcome outcome, int currentRoom)
    {
        if (outcome is not { Action: (int)CampusAction.GoAway, Response: (int)CampusResponse.Accepted })
            return null;

        // 5A85D0 assigns the MP_tousou destination to the dismissed participant.
        int destination = routes.DismissalRoom(currentRoom);

        return destination is >= 0 and < PublicNavigationRoomCount && destination != currentRoom ? destination : null;
    }

    private const int MinimumRoomRoutePoints = 2;
    private const double PursuitRefreshSeconds = 0.25;
    private const float ApproachTolerance = 0.01f;
    private const float RouteDirectionTolerance = 0.001f;
    internal const float ConversationDistance = 10;
    private const float ClassmateClearance = ConversationDistance;
    private static readonly CampusControllerMotion StationaryMotion = new(false, false, 1f);

    private readonly Queue<int> _rooms = [];
    private readonly Queue<Vector3> _waypoints = [];
    private string? _exitFrame;
    private Vector3? _approachGoal;
    private double _pursuitRefresh;
    private bool _arriving;
    private bool _advanceRequested;

    internal int? PursuitSeat
    {
        get; private set;
    }
    internal int? QueuedPursuitSeat
    {
        get; private set;
    }
    internal int? ActivityDestination
    {
        get; set;
    }
    internal bool WalkInsideOnArrival
    {
        get; set;
    }
    internal int? NextRoom => _rooms.TryPeek(out int room) ? room : null;
    internal int? DestinationRoom => _rooms.Count == 0 ? null : _rooms.Last();
    internal bool Walking => _waypoints.Count > 0;
    internal bool HasRoute => _rooms.Count > 0;
    internal bool AdvanceRequested => _advanceRequested;
    internal bool InDoorway => _arriving;
    internal bool CanRefreshPursuit => PursuitSeat.HasValue && !_arriving && !FinalDoorwaySegment;
    internal bool Approaching => _approachGoal.HasValue;
    internal CampusControllerMotion ManualMotion { get; private set; } = StationaryMotion;

    internal bool FinalDoorwaySegment => _exitFrame is not null && _waypoints.Count == 1;

    internal CampusPlayerTravelCheckpoint CaptureCheckpoint()
    {
        return new(_rooms.ToArray(), _waypoints.ToArray(), ManualMotion)
        {
            ExitFrame = _exitFrame,
            ApproachGoal = _approachGoal,
            PursuitRefresh = _pursuitRefresh,
            Arriving = _arriving,
            AdvanceRequested = _advanceRequested,
            PursuitSeat = PursuitSeat,
            QueuedPursuitSeat = QueuedPursuitSeat,
            ActivityDestination = ActivityDestination,
            DismissalDestination = DismissalDestination,
            WalkInsideOnArrival = WalkInsideOnArrival
        };
    }

    internal void RestoreCheckpoint(CampusPlayerTravelCheckpoint checkpoint)
    {
        _rooms.Clear();
        foreach (int room in checkpoint.Rooms)
            _rooms.Enqueue(room);

        _waypoints.Clear();
        foreach (var waypoint in checkpoint.Waypoints)
            _waypoints.Enqueue(waypoint);

        _exitFrame = checkpoint.ExitFrame;
        _approachGoal = checkpoint.ApproachGoal;
        _pursuitRefresh = checkpoint.PursuitRefresh;
        _arriving = checkpoint.Arriving;
        _advanceRequested = checkpoint.AdvanceRequested;
        PursuitSeat = checkpoint.PursuitSeat;
        QueuedPursuitSeat = checkpoint.QueuedPursuitSeat;
        ActivityDestination = checkpoint.ActivityDestination;
        DismissalDestination = checkpoint.DismissalDestination;
        WalkInsideOnArrival = checkpoint.WalkInsideOnArrival;
        ManualMotion = checkpoint.ManualMotion;
    }

    internal void ResetManualMotion()
    {
        ManualMotion = StationaryMotion;
    }

    internal void SetRunning(bool running)
    {
        ManualMotion = new(running, running, ManualMotion.Rate);
    }

    internal void SetRate(float rate)
    {
        ManualMotion = ManualMotion with
        {
            Rate = rate
        };
    }

    internal IReadOnlyList<int>? PlanRoute(int origin, int destination)
    {
        var rooms = routes.GetRoute(origin, destination);

        return rooms.Count >= MinimumRoomRoutePoints ? rooms : null;
    }

    internal void QueueRoute(IReadOnlyList<int> rooms)
    {
        for (int index = 1; index < rooms.Count; index++)
            _rooms.Enqueue(rooms[index]);
    }

    internal bool SetDoor(CampusDoorPath path)
    {
        _exitFrame = path.ExitFrame;

        return path.Points.Count > 0 && _exitFrame is not null;
    }

    internal CampusRoomCrossing? TakeCrossing()
    {
        if (_exitFrame is not { } exitFrame)
            return null;

        _exitFrame = null;
        int destination = _rooms.Dequeue();
        bool walkInside = DismissalDestination == destination || !HasRoute && WalkInsideOnArrival;
        if (!HasRoute)
            WalkInsideOnArrival = false;

        return new(destination, exitFrame, walkInside);
    }

    internal void BeginArrival()
    {
        _arriving = true;
    }

    internal bool TakeArrival()
    {
        bool arriving = _arriving;
        _arriving = false;

        return arriving;
    }

    internal void QueuePursuit(int seat)
    {
        QueuedPursuitSeat = seat;
    }

    internal void ClearQueuedPursuit(int seat)
    {
        if (QueuedPursuitSeat == seat)
            QueuedPursuitSeat = null;
    }

    internal void BeginPursuit(int seat, bool refreshImmediately = false)
    {
        PursuitSeat = seat;
        _pursuitRefresh = refreshImmediately ? 0 : PursuitRefreshSeconds;
    }

    internal void BeginApproach(Vector3 goal)
    {
        _approachGoal = goal;
    }

    internal static bool WithinApproachDistance(Vector3 position, Vector3 goal)
    {
        return position.DistanceTo(goal) <= ClassmateClearance;
    }

    internal bool ContinueApproach(Vector3 position, Vector3 goal)
    {
        return PursuitSeat.HasValue && position.DistanceTo(goal) > ClassmateClearance + ApproachTolerance;
    }

    internal int? FinishPursuit()
    {
        int? seat = PursuitSeat;
        _waypoints.Clear();
        PursuitSeat = null;
        _approachGoal = null;

        return seat;
    }

    internal CampusPursuitUpdate RefreshPursuit(double delta, CampusActorLocation player, CampusActorLocation target)
    {
        // 559330 tests the current target position during movement.
        if (target.Room == player.Room && WithinApproachDistance(player.Pose.Origin, target.Pose.Origin))
            return CampusPursuitUpdate.Arrive;

        _pursuitRefresh -= delta;
        if (_pursuitRefresh > 0)
            return CampusPursuitUpdate.None;

        _pursuitRefresh = PursuitRefreshSeconds;
        if (target.Room != (DestinationRoom ?? player.Room))
            return CampusPursuitUpdate.Replan;

        if (_approachGoal is not { } goal || goal.IsEqualApprox(target.Pose.Origin))
            return CampusPursuitUpdate.None;

        _waypoints.Clear();

        return CampusPursuitUpdate.Approach;
    }

    internal static Vector3? ApproachContact(Vector3 start, Vector3 stepEnd, Vector3 target)
    {
        // 559330 measures contact against the live target instead of the sampled route goal.
        var step = stepEnd - start;
        var toTarget = target - start;
        float projection = toTarget.Dot(step);
        if (projection <= 0)
            return null;

        float stepLengthSquared = step.LengthSquared();
        float discriminant = projection * projection - stepLengthSquared * (toTarget.LengthSquared() - ClassmateClearance * ClassmateClearance);
        if (discriminant < 0)
            return null;

        float fraction = (projection - Mathf.Sqrt(discriminant)) / stepLengthSquared;

        return fraction > 1 ? null : start.Lerp(stepEnd, Mathf.Max(0, fraction));
    }

    internal void QueueWaypoints(IReadOnlyList<Vector3> points)
    {
        foreach (var point in points)
            _waypoints.Enqueue(point);

        SetRunning(points.Count > 0);
    }

    internal void RecheckPath(CampusActorLocation player)
    {
        routes.UpdatePath(player.Room, player.Pose.Origin, _waypoints);
    }

    internal CampusTravelStep? Step(CampusActorLocation player, float distance)
    {
        if (!_waypoints.TryPeek(out var waypoint))
            return null;

        var offset = waypoint - player.Pose.Origin;
        float horizontalDistance = new Vector2(offset.X, offset.Z).Length();
        float? yaw = horizontalDistance > RouteDirectionTolerance ? Mathf.Atan2(offset.X, offset.Z) : null;
        if (distance >= horizontalDistance)
            return new(waypoint, yaw, distance - horizontalDistance);

        var nextPosition = player.Pose.Origin.Lerp(waypoint, distance / horizontalDistance);
        if (routes.FloorHeight(player.Room, nextPosition) is { } height)
            nextPosition.Y = height;

        return new(nextPosition, yaw, null);
    }

    internal void CompleteWaypoint()
    {
        _waypoints.Dequeue();
    }

    internal void ClearWaypoints()
    {
        _waypoints.Clear();
    }

    internal void ClearRoute()
    {
        _rooms.Clear();
    }

    internal void Stop()
    {
        _rooms.Clear();
        _waypoints.Clear();
        _exitFrame = null;
        PursuitSeat = null;
        QueuedPursuitSeat = null;
        _approachGoal = null;
        _arriving = false;
        WalkInsideOnArrival = false;
        SetRunning(false);
    }

    internal bool Arrived(int currentRoom, int destination)
    {
        return currentRoom == destination && !HasRoute && !Walking;
    }

    internal bool CompleteActivityArrival(int currentRoom)
    {
        if (ActivityDestination != currentRoom || HasRoute || Walking)
            return false;

        ActivityDestination = null;

        return true;
    }

    internal void DeferAdvance(bool manual)
    {
        _advanceRequested |= manual;
    }

    internal bool TakeAdvance(bool manual)
    {
        bool requested = manual || _advanceRequested;
        _advanceRequested = false;

        return requested;
    }
}
