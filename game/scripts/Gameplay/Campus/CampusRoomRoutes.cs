using Godot;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusAnchorPath(IReadOnlyList<Vector3> Points, Transform3D Pose);
internal readonly record struct CampusDoorPath(IReadOnlyList<Vector3> Points, string? ExitFrame);
internal sealed record CampusRoomDoor(int Destination, string[] Anchors, bool RequiresFollower);
internal sealed record CampusRoomRouteData(string RouteTable, int[] Exits, IReadOnlyList<CampusRoomDoor> Doors);
internal sealed record CampusRoomRouteRow(int Destination, int[] Path);

internal sealed class CampusRoomRoutes(Func<int, CampusRoomRouteData?> readRoom, Func<int, CampusRoomNavigation?> readNavigation, Func<string, IEnumerable<CampusRoomRouteRow>> readRoutes, Func<Dictionary<int, int>> readDismissalRooms)
{
    private const int MinimumDetourPoints = 2;
    private readonly Dictionary<int, Dictionary<int, int[]>> _routes = [];
    private Dictionary<int, int>? _dismissalRooms;

    internal Action<int>? AnticipateNavigation { get; init; }

    internal bool HasExit(int origin, int destination) => GetExits(origin).Contains(destination);

    internal IReadOnlyList<int> GetExits(int roomId) => readRoom(roomId)?.Exits ?? [];

    internal float? FloorHeight(int roomId, Vector3 position) => readNavigation(roomId) is { } navigation && navigation.TryFloorHeight(position, out float height) ? height : null;

    internal CampusAnchorPath PathToHotspot(int roomId, Vector3 start, string? anchor)
    {
        Transform3D pose = Transform3D.Identity;

        if (anchor is null || readNavigation(roomId) is not { } navigation || !navigation.TryAnchor(anchor, out pose))
            return new CampusAnchorPath([], pose);

        return new CampusAnchorPath(navigation.PathTo(start, pose.Origin, anchor), pose);
    }

    internal IReadOnlyList<Vector3> PathIntoView(int roomId, Vector3 start, Func<Vector3, bool> isVisible)
    {
        if (isVisible(start) || readNavigation(roomId) is not { } navigation)
            return [];

        // Some reciprocal doors enter from beyond the fixed camera. Continue to a native URO anchor.
        IOrderedEnumerable<Vector3> candidates = navigation.WanderPoints.Select(point => point.Origin).Where(isVisible).OrderBy(start.DistanceSquaredTo);

        foreach (Vector3 candidate in candidates)
        {
            IReadOnlyList<Vector3> path = navigation.PathTo(start, candidate);

            if (path.Count > 0)
                return path;
        }

        return [];
    }

    internal Vector3[] PathToClassmate(int roomId, Vector3 start, Vector3 destination) =>
        // 554BC0/5559E0 route to the live model position, including poses along authored exits through NO_jimen.
        readNavigation(roomId)?.PathTo(start, destination, actorGoal: true) ?? [];

    internal ReadOnlySpan<CampusRoomAnchor> WanderAnchors(int roomId) => readNavigation(roomId) is { } navigation ? navigation.WanderAnchors : [];

    internal IReadOnlyList<Vector3> PathToRoomPoint(int roomId, Vector3 start, CampusRoomAnchor anchor) => readNavigation(roomId)?.PathTo(start, anchor.Pose.Origin, anchor.Name) ?? [];

    internal bool CrossesWall(int roomId, Vector3 start, Vector3 finish) => readNavigation(roomId)?.CrossesWall(start, finish) ?? false;

    internal void UpdatePath(int roomId, Vector3 start, Queue<Vector3> points, Vector3 goal)
    {
        if (points.Count < MinimumDetourPoints)
            return;

        if (CrossesWall(roomId, start, goal))
            return;

        points.Clear();
        points.Enqueue(goal);
    }

    internal IReadOnlyList<Vector3> PathToStationExit(Vector3 start, int destination, int variant)
    {
        // 4E13B0 selects the appropriate TO anchor in MP39 for the activity's destination.
        if (readNavigation((int)CampusRoom.Station) is not { } navigation || DoorExitAnchor((int)CampusRoom.Station, destination, variant) is not { } anchor)
            return [];

        var anchorName = $"MP39_TO_MP{destination:00}_{variant:00}";

        return navigation.PathTo(start, anchor.Origin, anchorName);
    }

    internal IReadOnlyList<Vector3> PathToActivityStationExit(Vector3 start, int destination, Func<int> draw)
    {
        const int firstExit = 0;
        const int secondExit = 1;

        if (DoorExitAnchor((int)CampusRoom.Station, destination, secondExit) is null)
            return PathToStationExit(start, destination, firstExit);

        // 4E13B0 requests an unspecific exit ordinal and 5028B0 shuffles the matching anchors.
        int[] exits =
        [
            firstExit,
            secondExit
        ];

        CampusRandom.Shuffle(exits, draw);

        foreach (int exit in exits)
        {
            IReadOnlyList<Vector3> path = PathToStationExit(start, destination, exit);

            if (path.Count != 0)
                return path;
        }

        return [];
    }

    internal Transform3D? DoorExitAnchor(int room, int destination, int variant)
    {
        var anchorName = $"MP{room:00}_TO_MP{destination:00}_{variant:00}";

        return readNavigation(room) is { } navigation && navigation.TryAnchor(anchorName, out Transform3D anchor) ? anchor : null;
    }

    internal Transform3D? SeatPose(int roomId, int seat) => readNavigation(roomId)?.SeatPose(seat);

    internal CampusDoorPath PathToDoor(int origin, Vector3 start, int destination, CampusRoomDoor? selected = null) => FindDoorPath(new DoorPathRequest(origin, start, destination, false), selected);

    internal IReadOnlyList<Vector3> PathToSpecialDoor(int origin, Vector3 start, int destination, CampusRoomDoor? selected = null) => FindDoorPath(new DoorPathRequest(origin, start, destination, true), selected).Points;

    private CampusDoorPath FindDoorPath(DoorPathRequest request, CampusRoomDoor? selected)
    {
        (int origin, Vector3 start, int destination, bool special) = request;
        string? exitFrame = null;

        if (readRoom(origin) is not { } room || readNavigation(origin) is not { } navigation)
            return new CampusDoorPath([], exitFrame);

        IReadOnlyList<Vector3> shortest = [];
        float shortestLength = float.PositiveInfinity;

        if (selected is not null && selected.Destination == destination && selected.RequiresFollower == special)
            Consider(selected);
        else
            foreach (CampusRoomDoor door in room.Doors)
            {
                if (door.Destination == destination && door.RequiresFollower == special)
                    Consider(door);
            }

        return new CampusDoorPath(shortest, exitFrame);

        void Consider(CampusRoomDoor door)
        {
            foreach (string name in door.Anchors)
            {
                if (!navigation.TryAnchor(name, out Transform3D anchor) || (!special && Reciprocal(origin, destination, name) is null))
                    continue;

                Vector3[] path = navigation.PathTo(start, anchor.Origin, name);

                if (path.Length == 0)
                    continue;

                float pathLength = 0;
                Vector3 previousPoint = start;

                foreach (Vector3 point in path)
                {
                    pathLength += previousPoint.DistanceTo(point);
                    previousPoint = point;
                }

                if (pathLength < shortestLength)
                {
                    shortestLength = pathLength;
                    shortest = path;
                    exitFrame = name;
                }
            }
        }
    }

    internal Transform3D? Crossing(int origin, int destination, string exitFrame) => Reciprocal(origin, destination, exitFrame) is { } arrival ? Upright(arrival) : null;

    internal Transform3D? Reciprocal(int origin, int destination, string exitFrame)
    {
        if (readRoom(destination) is not { } room || readNavigation(destination) is not { } navigation)
            return null;

        int ordinalOffset = exitFrame.LastIndexOf('_') + 1;
        ReadOnlySpan<char> ordinal = exitFrame.AsSpan(ordinalOffset);
        Transform3D? fallback = null;

        foreach (CampusRoomDoor door in room.Doors)
        {
            if (door.Destination != origin)
                continue;

            foreach (string name in door.Anchors)
            {
                if (!navigation.TryAnchor(name, out Transform3D pose))
                    continue;

                int nameOrdinalOffset = name.LastIndexOf('_') + 1;
                ReadOnlySpan<char> nameOrdinal = name.AsSpan(nameOrdinalOffset);

                if (nameOrdinal.Equals(ordinal, StringComparison.Ordinal))
                    return pose;

                fallback ??= pose;
            }
        }

        return fallback;
    }

    internal static Transform3D Upright(Transform3D pose)
    {
        Vector3 upAxis = Vector3.Up;
        float yawRadians = Mathf.Atan2(pose.Basis.Z.X, pose.Basis.Z.Z);
        var yawBasis = new Basis(upAxis, yawRadians);

        return new Transform3D(yawBasis, pose.Origin);
    }

    internal int DismissalRoom(int roomId)
    {
        _dismissalRooms ??= readDismissalRooms();

        return _dismissalRooms.GetValueOrDefault(roomId, -1);
    }

    internal IReadOnlyList<int> GetRoute(int origin, int destination)
    {
        if (origin == destination)
            return readRoom(origin)?.RouteTable is null ? [] : [origin];

        if (!_routes.TryGetValue(origin, out Dictionary<int, int[]>? routes))
        {
            if (readRoom(origin)?.RouteTable is not { } file || readRoom(destination)?.RouteTable is null)
                return [];

            routes = ReadRoutes(origin, file);
            _routes.Add(origin, routes);
        }

        return routes.TryGetValue(destination, out int[]? path) ? path : [];
    }

    private Dictionary<int, int[]> ReadRoutes(int origin, string file)
    {
        var routes = new Dictionary<int, int[]>();

        foreach (CampusRoomRouteRow row in readRoutes(file))
        {
            int[] path = row.Path;

            if (path[0] != origin || path[^1] != row.Destination)
                continue;

            CampusRoomRouteData? previous = null;

            foreach (int roomId in path)
            {
                CampusRoomRouteData? current = readRoom(roomId);

                if (current?.RouteTable is null || (previous is not null && !previous.Exits.AsSpan().Contains(roomId)))
                {
                    previous = null;

                    break;
                }

                previous = current;
            }

            if (previous is not null)
                routes.TryAdd(row.Destination, path);
        }

        return routes;
    }

    private readonly record struct DoorPathRequest(int Origin, Vector3 Start, int Destination, bool Special);
}