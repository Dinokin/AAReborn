using Godot;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusRoomAnchorGroups(string Wander, string Exit, string Seats);
internal readonly record struct CampusRoomTriangle(Vector3 A, Vector3 B, Vector3 C);
internal readonly record struct CampusRoomAnchor(string Name, Transform3D Pose);

internal sealed record CampusRoomNavigationData(Dictionary<string, Transform3D> FramePoses, CampusRoomTriangle[] Floor, CampusRoomTriangle[] Forbidden, CampusRoomTriangle[] Walls)
{
    internal required CampusRoomAnchor[] Wander { get; init; }
    internal required CampusRoomAnchor[] Exits { get; init; }
    internal required CampusRoomAnchor[] Seats { get; init; }
    internal required int[][] Routes { get; init; }
}

internal sealed class CampusRoomNavigation
{
    private const float FloorProbeHeight = 35;
    private const float FlatEdgeTolerance = 0.0001f;
    private const int MinimumSkippableRouteNodes = 3;
    private const float ForbiddenHeightTolerance = 0.005f;
    private const float BarycentricMinimum = -1e-5f;
    private const float BarycentricMaximumSum = 1.00001f;
    private readonly Dictionary<string, int> _anchorNames;
    private readonly CampusRoomAnchor[] _anchors;

    private readonly HeightTriangle[] _floorHeights;
    private readonly HeightTriangle[] _forbidden;
    private readonly Dictionary<string, Transform3D> _framePoses;
    private readonly int[][] _routes;
    private readonly CampusRoomAnchor[] _seats;
    private readonly Edge[] _walls;
    private readonly int _wanderCount;

    internal CampusRoomNavigation(CampusRoomNavigationData layout)
    {
        _framePoses = layout.FramePoses;
        _floorHeights = Array.ConvertAll(layout.Floor, HeightTriangle.From);
        _forbidden = Array.ConvertAll(layout.Forbidden, HeightTriangle.From);
        _walls = ReadWalls(layout.Walls);
        _wanderCount = layout.Wander.Length;

        _anchors =
        [
            .. layout.Wander,
            .. layout.Exits
        ];

        _anchorNames = new Dictionary<string, int>(_anchors.Length, StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < _anchors.Length; index++)
            _anchorNames.TryAdd(_anchors[index].Name, index);

        _seats = layout.Seats;
        _routes = layout.Routes;
    }

    internal ReadOnlySpan<CampusRoomAnchor> WanderAnchors => _anchors.AsSpan(0, _wanderCount);

    internal IEnumerable<Transform3D> WanderPoints
    {
        get { return _anchors.Take(_wanderCount).Select(anchor => anchor.Pose); }
    }

    internal Transform3D? SeatPose(int seat) => (uint)seat < _seats.Length ? _seats[seat].Pose : null;

    internal IEnumerable<Transform3D> WalkableWanderPoints()
    {
        foreach (Transform3D anchor in WanderPoints)
        {
            Vector3 point = anchor.Origin;

            if (!TryFloorHeight(point, out float height))
                continue;

            point.Y = height;

            if (!IsForbidden(point))
                yield return new Transform3D(anchor.Basis, point);
        }
    }

    internal bool TryAnchor(string name, out Transform3D pose)
    {
        if (!_anchorNames.TryGetValue(name, out int index))
            return _framePoses.TryGetValue(name, out pose);

        pose = _anchors[index].Pose;

        return true;
    }

    internal Vector3? FloorAt(Vector3 origin, Vector3 direction)
    {
        float nearest = float.PositiveInfinity;
        Vector3? point = null;

        // Godot geometry_3d.h ray_intersects_triangle uses CMP_EPSILON rather than Mathf.Epsilon.
        const float rayTolerance = 0.00001f;

        foreach (ref readonly HeightTriangle triangle in _floorHeights.AsSpan())
        {
            Vector3 perpendicular = direction.Cross(triangle.AC);
            float determinant = triangle.AB.Dot(perpendicular);

            if (Mathf.Abs(determinant) < rayTolerance)
                continue;

            float inverse = 1f / determinant;
            Vector3 offset = origin - triangle.Origin;
            float u = inverse * offset.Dot(perpendicular);

            if (u is < 0 or > 1)
                continue;

            Vector3 normal = offset.Cross(triangle.AB);
            float v = inverse * direction.Dot(normal);

            if (v < 0 || u + v > 1)
                continue;

            float time = inverse * triangle.AC.Dot(normal);

            if (!(time > rayTolerance))
                continue;

            Vector3 position = origin + direction * time;
            float distance = origin.DistanceSquaredTo(position);

            if (distance >= nearest)
                continue;

            nearest = distance;
            point = position;
        }

        return point;
    }

    internal bool TryFloorHeight(Vector3 position, out float height)
    {
        float ceiling = position.Y + FloorProbeHeight;

        foreach (ref readonly HeightTriangle triangle in _floorHeights.AsSpan())
        {
            if (TryHeight(triangle, position, out height) && height <= ceiling)
                return true;
        }

        height = position.Y;

        return false;
    }

    internal Vector3[] PathTo(Vector3 startRoomPosition, Vector3 goal, string? anchorName = null, bool actorGoal = false)
    {
        int destination = anchorName is null && !actorGoal ? FindAnchor(goal) : -1;

        if (destination < 0 && anchorName is null && !actorGoal)
        {
            if (!TryFloorHeight(goal, out float height))
                return [];

            goal.Y = height;

            if (IsForbidden(goal))
                return [];
        }

        if (!CrossesWall(startRoomPosition, goal))
            return [goal];

        if (_routes.Length == 0)
            return [];

        if (anchorName is not null)
            destination = _anchorNames.GetValueOrDefault(anchorName, -1);
        else if (actorGoal)
            destination = FindAnchor(goal);

        if (destination < 0)
        {
            int fallback = -1;
            float closest = float.PositiveInfinity;
            float visible = float.PositiveInfinity;

            for (var index = 0; index < _wanderCount; index++)
            {
                Vector3 anchor = _anchors[index].Pose.Origin;
                float distance = anchor.DistanceSquaredTo(goal);

                if (fallback < 0 || distance.CompareTo(closest) < 0)
                {
                    fallback = index;
                    closest = distance;
                }

                if ((destination < 0 || distance.CompareTo(visible) < 0) && !CrossesWall(anchor, goal))
                {
                    destination = index;
                    visible = distance;
                }
            }

            if (destination < 0)
                destination = fallback;

            if (destination < 0)
                return [];
        }

        int[]? selected = null;
        var firstRouteNodeIndex = 0;
        float shortestLength = float.PositiveInfinity;
        var visibleRoute = false;

        for (int index = destination; index < _routes.Length; index += _anchors.Length)
        {
            int[] route = _routes[index];

            if (route.Length == 0)
                continue;

            bool visible = !CrossesWall(startRoomPosition, _anchors[route[0]].Pose.Origin);

            if (visibleRoute && !visible)
                continue;

            if (visible && !visibleRoute)
            {
                visibleRoute = true;
                selected = null;
                shortestLength = float.PositiveInfinity;
                firstRouteNodeIndex = 0;
            }

            selected ??= route;
            int initial = route.Length >= MinimumSkippableRouteNodes && !CrossesWall(startRoomPosition, _anchors[route[1]].Pose.Origin) ? 1 : 0;
            float routeLength = 0;
            Vector3 previousWaypointRoomPosition = startRoomPosition;

            for (int routeNodeIndex = initial; routeNodeIndex < route.Length; routeNodeIndex++)
            {
                Vector3 nextWaypointRoomPosition = _anchors[route[routeNodeIndex]].Pose.Origin;
                routeLength += previousWaypointRoomPosition.DistanceTo(nextWaypointRoomPosition);
                previousWaypointRoomPosition = nextWaypointRoomPosition;
            }

            if (routeLength < shortestLength)
            {
                shortestLength = routeLength;
                selected = route;
                firstRouteNodeIndex = initial;
            }
        }

        if (selected is null)
            return [];

        int count = selected.Length - firstRouteNodeIndex;
        bool appendGoal = !_anchors[selected[^1]].Pose.Origin.IsEqualApprox(goal);
        var points = new Vector3[appendGoal ? count + 1 : count];

        for (var index = 0; index < count; index++)
            points[index] = _anchors[selected[index + firstRouteNodeIndex]].Pose.Origin;

        if (appendGoal)
            points[^1] = goal;

        return points;
    }

    private int FindAnchor(Vector3 goal)
    {
        for (var index = 0; index < _anchors.Length; index++)
        {
            if (_anchors[index].Pose.Origin.IsEqualApprox(goal))
                return index;
        }

        return -1;
    }

    internal bool CrossesWall(Vector3 startRoomPosition, Vector3 finish)
    {
        Vector2 origin = Plane(startRoomPosition);
        Vector2 movement = Plane(finish) - origin;

        foreach (Edge wall in _walls)
        {
            if (Crosses(origin, movement, wall))
                return true;
        }

        return false;
    }

    private bool IsForbidden(Vector3 position)
    {
        foreach (ref readonly HeightTriangle triangle in _forbidden.AsSpan())
        {
            if (TryHeight(triangle, position, out float height) && height <= position.Y + ForbiddenHeightTolerance)
                return true;
        }

        return false;
    }

    private static bool TryHeight(in HeightTriangle triangle, Vector3 position, out float height)
    {
        height = position.Y;

        if (triangle.Determinant == 0)
            return false;

        Vector2 point = Plane(position) - Plane(triangle.Origin);
        float barycentricB = point.Cross(Plane(triangle.AC)) / triangle.Determinant;

        if (barycentricB < BarycentricMinimum)
            return false;

        float barycentricC = Plane(triangle.AB).Cross(point) / triangle.Determinant;

        if (barycentricC < BarycentricMinimum || barycentricB + barycentricC > BarycentricMaximumSum)
            return false;

        height = triangle.Origin.Y + barycentricB * triangle.AB.Y + barycentricC * triangle.AC.Y;

        return true;
    }

    private static bool Crosses(Vector2 segmentStartXZ, Vector2 movement, Edge edge)
    {
        float determinant = movement.Cross(edge.Span);

        if (determinant == 0)
            return false;

        Vector2 relative = edge.A - segmentStartXZ;
        float time = relative.Cross(edge.Span) / determinant;

        if (!(time > 0 && time <= 1))
            return false;

        float along = relative.Cross(movement) / determinant;

        return along is >= 0 and <= 1;
    }

    private static Vector2 Plane(Vector3 point) => new(point.X, point.Z);

    private static Edge[] ReadWalls(ReadOnlySpan<CampusRoomTriangle> triangles)
    {
        var edges = new Edge[triangles.Length];
        var count = 0;

        foreach (ref readonly CampusRoomTriangle triangle in triangles)
        {
            // Native 0x506940 picks the first horizontal edge in AB, AC, BC order.
            if (HasFlatHeight(triangle.A, triangle.B))
                edges[count++] = WallEdge(triangle.A, triangle.B);
            else if (HasFlatHeight(triangle.A, triangle.C))
                edges[count++] = WallEdge(triangle.A, triangle.C);
            else if (HasFlatHeight(triangle.B, triangle.C))
                edges[count++] = WallEdge(triangle.B, triangle.C);
        }

        return count == edges.Length ? edges : edges[..count];

        static Edge WallEdge(Vector3 first, Vector3 second)
        {
            Vector2 origin = Plane(first);

            return new Edge(origin, Plane(second) - origin);
        }
    }

    private static bool HasFlatHeight(Vector3 firstPoint, Vector3 secondPoint)
    {
        float difference = firstPoint.Y - secondPoint.Y;

        return Mathf.Abs(difference) <= FlatEdgeTolerance;
    }

    private readonly record struct Edge(Vector2 A, Vector2 Span);

    private readonly record struct HeightTriangle(Vector3 Origin, Vector3 AB, Vector3 AC, float Determinant)
    {
        internal static HeightTriangle From(CampusRoomTriangle triangle)
        {
            Vector3 ab = triangle.B - triangle.A;
            Vector3 ac = triangle.C - triangle.A;

            return new HeightTriangle(triangle.A, ab, ac, Plane(ab).Cross(Plane(ac)));
        }
    }
}