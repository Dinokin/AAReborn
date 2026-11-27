using Godot;
using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Campus;

internal sealed record CampusRoomDoor(int Destination, string[] Anchors, bool RequiresFollower);
internal sealed record CampusRoomRouteData(string RouteTable, int[] Exits, IReadOnlyList<CampusRoomDoor> Doors);
internal sealed record CampusRoomRouteRow(int Destination, int[] Path);

internal sealed class CampusRoomRoutes(Func<int, CampusRoomRouteData?> readRoom, Func<int, CampusRoomNavigation?> readNavigation, Func<string, IEnumerable<CampusRoomRouteRow>> readRoutes, Func<Dictionary<int, int>> readDismissalRooms)
{
    private const int MinimumDetourPoints = 2;
    private sealed record DoorPathRequest(int Origin, Vector3 Start, int Destination, bool Special);
    private readonly Dictionary<int, Dictionary<int, int[]>> _routes = [];
    private Dictionary<int, int>? _dismissalRooms;

    internal bool HasExit(int origin, int destination)
    {
        return GetExits(origin).Contains(destination);
    }

    internal IReadOnlyList<int> GetExits(int roomId)
    {
        return readRoom(roomId)?.Exits ?? [];
    }

    private CampusRoomNavigation? Navigation(int roomId)
    {
        return readNavigation(roomId);
    }

    internal float? FloorHeight(int roomId, Vector3 position)
    {
        return Navigation(roomId) is { } navigation && navigation.TryFloorHeight(position, out float height) ? height : null;
    }

    internal IReadOnlyList<Vector3> PathToClassmate(int roomId, Vector3 start, Vector3 destination)
    {
        // 554BC0/5559E0 route to the live model position, including poses along authored exits through NO_jimen.
        return Navigation(roomId)?.PathTo(start, destination, actorGoal: true) ?? [];
    }

    internal IEnumerable<CampusRoomAnchor> WanderAnchors(int roomId)
    {
        return Navigation(roomId)?.WanderAnchors ?? [];
    }

    internal IReadOnlyList<Vector3> PathToRoomPoint(int roomId, Vector3 start, CampusRoomAnchor anchor)
    {
        return Navigation(roomId)?.PathTo(start, anchor.Pose.Origin, anchor.Name) ?? [];
    }

    internal bool CrossesWall(int roomId, Vector3 start, Vector3 finish)
    {
        return Navigation(roomId)?.CrossesWall(start, finish) ?? false;
    }

    internal void UpdatePath(int roomId, Vector3 start, Queue<Vector3> points)
    {
        if (points.Count < MinimumDetourPoints)
        {
            return;
        }

        var goal = points.Last();
        if (CrossesWall(roomId, start, goal))
        {
            return;
        }

        points.Clear();
        points.Enqueue(goal);
    }

    internal IReadOnlyList<Vector3> PathToStationExit(Vector3 start, int destination, int variant)
    {
        // 4E13B0 selects the appropriate TO anchor in MP39 for the activity's destination.
        if (Navigation((int)CampusRoom.Station) is not { } navigation ||
            DoorExitAnchor((int)CampusRoom.Station, destination, variant) is not { } anchor)
        {
            return [];
        }

        string anchorName = $"MP39_TO_MP{destination:00}_{variant:00}";

        return navigation.PathTo(start, anchor.Origin, anchorName);
    }

    internal IReadOnlyList<Vector3> PathToActivityStationExit(Vector3 start, int destination, Func<int> draw)
    {
        const int firstExit = 0;
        const int secondExit = 1;
        if (DoorExitAnchor((int)CampusRoom.Station, destination, secondExit) is null)
            return PathToStationExit(start, destination, firstExit);

        // 4E13B0 requests an unspecific exit ordinal and 5028B0 shuffles the matching anchors.
        int[] exits = [firstExit, secondExit];
        CampusRandom.Shuffle(exits, draw);
        foreach (int exit in exits)
        {
            var path = PathToStationExit(start, destination, exit);
            if (path.Count != 0)
                return path;
        }

        return [];
    }

    internal Transform3D? DoorExitAnchor(int room, int destination, int variant)
    {
        string anchorName = $"MP{room:00}_TO_MP{destination:00}_{variant:00}";

        return Navigation(room) is { } navigation && navigation.TryAnchor(anchorName, out var anchor) ? anchor : null;
    }

    internal Transform3D? SeatPose(int roomId, int seat)
    {
        return Navigation(roomId)?.SeatPose(seat);
    }

    internal CampusDoorPath PathToDoor(int origin, Vector3 start, int destination, CampusRoomDoor? selected = null)
    {
        return FindDoorPath(new(origin, start, destination, Special: false), selected);
    }

    internal IReadOnlyList<Vector3> PathToSpecialDoor(int origin, Vector3 start, int destination, CampusRoomDoor? selected = null)
    {
        return FindDoorPath(new(origin, start, destination, Special: true), selected).Points;
    }

    private CampusDoorPath FindDoorPath(DoorPathRequest request, CampusRoomDoor? selected)
    {
        var (origin, start, destination, special) = request;
        string? exitFrame = null;
        if (readRoom(origin) is not { } room || Navigation(origin) is not { } navigation)
        {
            return new([], exitFrame);
        }

        IEnumerable<CampusRoomDoor> doors = selected is { } clicked && clicked.Destination == destination && clicked.RequiresFollower == special
            ? [clicked] : room.Doors.Where(
                door => door.Destination == destination && door.RequiresFollower == special);
        var names = doors.SelectMany(
            door => door.Anchors).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        IReadOnlyList<Vector3> shortest = [];
        float shortestLength = float.PositiveInfinity;
        foreach (string name in names)
        {
            if (!navigation.TryAnchor(name, out var anchor) || !special && Reciprocal(origin, destination, name) is null)
            {
                continue;
            }

            var path = navigation.PathTo(start, anchor.Origin, name);
            if (path.Count == 0)
            {
                continue;
            }

            float pathLength = 0;
            var previousPoint = start;
            foreach (var point in path)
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

        return new(shortest, exitFrame);
    }

    internal CampusDoorCrossing? Crossing(int origin, int destination, string exitFrame)
    {
        if (Reciprocal(origin, destination, exitFrame) is not { } arrival)
        {
            return null;
        }

        var spawn = Upright(arrival);

        return new(spawn, null);
    }

    internal Transform3D? Reciprocal(int origin, int destination, string exitFrame)
    {
        if (readRoom(destination) is not { } room || Navigation(destination) is not { } navigation)
        {
            return null;
        }

        int ordinalOffset = exitFrame.LastIndexOf('_') + 1;
        var ordinal = exitFrame.AsSpan(ordinalOffset);
        Transform3D? fallback = null;
        foreach (string name in room.Doors.Where(
            door => door.Destination == origin).SelectMany(
                door => door.Anchors))
        {
            if (!navigation.TryAnchor(name, out var pose))
            {
                continue;
            }

            int nameOrdinalOffset = name.LastIndexOf('_') + 1;
            var nameOrdinal = name.AsSpan(nameOrdinalOffset);
            if (nameOrdinal.Equals(ordinal, StringComparison.Ordinal))
            {
                return pose;
            }

            fallback ??= pose;
        }

        return fallback;
    }

    internal static Transform3D Upright(Transform3D pose)
    {
        global::Godot.Vector3 upAxis = Vector3.Up;
        float yawRadians = Mathf.Atan2(pose.Basis.Z.X, pose.Basis.Z.Z);
        global::Godot.Basis yawBasis = new Basis(upAxis, yawRadians);

        return new(yawBasis, pose.Origin);
    }

    internal int DismissalRoom(int roomId)
    {
        _dismissalRooms ??= readDismissalRooms();

        return _dismissalRooms.GetValueOrDefault(roomId, -1);
    }

    internal IReadOnlyList<int> GetRoute(int origin, int destination)
    {
        if (readRoom(origin)?.RouteTable is not { } file || readRoom(destination)?.RouteTable is null)
        {
            return [];
        }

        if (origin == destination)
        {
            return [origin];
        }

        if (!_routes.TryGetValue(origin, out var routes))
        {
            routes = ReadRoutes(origin, file);
            _routes.Add(origin, routes);
        }

        return routes.TryGetValue(destination, out var path) ? path : [];
    }

    private Dictionary<int, int[]> ReadRoutes(int origin, string file)
    {
        var routes = new Dictionary<int, int[]>();
        foreach (var row in readRoutes(file))
        {
            var path = row.Path;
            bool valid = true;
            for (int stepIndex = 0; stepIndex < path.Length; stepIndex++)
            {
                if (readRoom(path[stepIndex])?.RouteTable is not null)
                {
                    if (stepIndex == 0)
                        continue;

                    int previousRoom = path[stepIndex - 1];
                    if (GetExits(previousRoom).Contains(path[stepIndex]))
                        continue;
                }

                valid = false;
                break;
            }
            if (valid && path[0] == origin && path[^1] == row.Destination)
                routes.TryAdd(row.Destination, path);
        }

        return routes;
    }
}
