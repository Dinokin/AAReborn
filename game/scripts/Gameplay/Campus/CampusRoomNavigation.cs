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

    private readonly record struct Edge(Vector2 A, Vector2 B);
    private readonly record struct HeightTriangle(Vector3 Origin, Vector3 AB, Vector3 AC, float Determinant)
    {
        internal static HeightTriangle From(CampusRoomTriangle triangle)
        {
            var ab = triangle.B - triangle.A;
            var ac = triangle.C - triangle.A;

            return new(triangle.A, ab, ac, Plane(ab).Cross(Plane(ac)));
        }
    }

    private readonly CampusRoomTriangle[] _floor;
    private readonly HeightTriangle[] _floorHeights;
    private readonly HeightTriangle[] _forbidden;
    private readonly Edge[] _walls;
    private readonly CampusRoomAnchor[] _anchors;
    private readonly CampusRoomAnchor[] _seats;
    private readonly Dictionary<string, Transform3D> _framePoses;
    private readonly int[][] _routes;
    private readonly int _wanderCount;

    internal CampusRoomNavigation(CampusRoomNavigationData layout)
    {
        _framePoses = layout.FramePoses;
        _floor = layout.Floor;
        _floorHeights = Array.ConvertAll(_floor, HeightTriangle.From);
        _forbidden = Array.ConvertAll(layout.Forbidden, HeightTriangle.From);
        _walls = layout.Walls.SelectMany(WallEdges).ToArray();
        _wanderCount = layout.Wander.Length;
        _anchors = layout.Wander.Concat(layout.Exits).ToArray();
        _seats = layout.Seats;
        _routes = layout.Routes;
    }

    internal Transform3D? SeatPose(int seat)
    {
        return (uint)seat < _seats.Length ? _seats[seat].Pose : null;
    }

    internal IEnumerable<CampusRoomAnchor> WanderAnchors => _anchors.Take(_wanderCount);

    internal IEnumerable<Transform3D> WanderPoints
    {
        get
        {
            return WanderAnchors.Select(
                anchor => anchor.Pose);
        }
    }

    internal IEnumerable<Transform3D> WalkableWanderPoints()
    {
        foreach (var anchor in WanderPoints)
        {
            var point = anchor.Origin;
            if (!TryFloorHeight(point, out float height))
            {
                continue;
            }

            point.Y = height;
            if (!IsForbidden(point))
            {
                yield return new Transform3D(anchor.Basis, point);
            }
        }
    }

    internal bool TryAnchor(string name, out Transform3D pose)
    {
        var anchor = Array.Find(
            _anchors,
            anchor => string.Equals(anchor.Name, name, StringComparison.OrdinalIgnoreCase));
        pose = anchor.Pose;

        return anchor.Name is not null || _framePoses.TryGetValue(name, out pose);
    }

    internal Vector3? FloorAt(Vector3 origin, Vector3 direction)
    {
        float nearest = float.PositiveInfinity;
        Vector3? point = null;
        foreach (var triangle in _floor)
        {
            if (Geometry3D.RayIntersectsTriangle(
                origin,
                direction,
                triangle.A,
                triangle.B,
                triangle.C)
                is { VariantType: Variant.Type.Vector3 } hit)
            {
                var position = hit.AsVector3();
                float distance = origin.DistanceSquaredTo(position);
                if (distance >= nearest)
                {
                    continue;
                }

                nearest = distance;
                point = position;
            }
        }

        return point;
    }

    internal bool TryFloorHeight(Vector3 position, out float height)
    {
        float ceiling = position.Y + FloorProbeHeight;
        foreach (ref readonly var triangle in _floorHeights.AsSpan())
        {
            if (TryHeight(triangle, position, out height) && height <= ceiling)
            {
                return true;
            }
        }

        height = position.Y;

        return false;
    }

    internal IReadOnlyList<Vector3> PathTo(Vector3 startRoomPosition, Vector3 goal, string? anchorName = null, bool actorGoal = false)
    {
        int destination = Array.FindIndex(
            _anchors,
            anchor => anchorName is null ? anchor.Pose.Origin.IsEqualApprox(goal) : string.Equals(anchor.Name, anchorName, StringComparison.OrdinalIgnoreCase));
        if (destination < 0 && anchorName is null && !actorGoal)
        {
            if (!TryFloorHeight(goal, out float height))
            {
                return [];
            }

            goal.Y = height;
            if (IsForbidden(goal))
            {
                return [];
            }
        }

        if (!CrossesWall(startRoomPosition, goal))
        {
            return [goal];
        }

        if (_routes.Length == 0)
        {
            return [];
        }

        if (destination < 0)
        {
            var nearest = NearestAnchors(goal).ToArray();
            destination = Array.FindIndex(
                nearest,
                anchorIndex => !CrossesWall(_anchors[anchorIndex].Pose.Origin, goal));
            destination = destination >= 0 ? nearest[destination] : nearest.FirstOrDefault(-1);
            if (destination < 0)
            {
                return [];
            }
        }

        var alternatives = new List<int[]>();
        for (int sourceAnchorIndex = 0; sourceAnchorIndex < _anchors.Length; sourceAnchorIndex++)
        {
            int[] route = _routes[sourceAnchorIndex * _anchors.Length + destination];
            if (route.Length > 0)
            {
                alternatives.Add(route);
            }
        }

        int visibleCount = 0;
        for (int index = 0; index < alternatives.Count; index++)
        {
            var route = alternatives[index];
            if (!CrossesWall(startRoomPosition, _anchors[route[0]].Pose.Origin))
                alternatives[visibleCount++] = route;
        }
        if (visibleCount > 0)
            alternatives.RemoveRange(visibleCount, alternatives.Count - visibleCount);
        if (alternatives.Count == 0)
        {
            return [];
        }

        int[] selected = alternatives[0];
        int firstRouteNodeIndex = 0;
        float shortestLength = float.PositiveInfinity;
        foreach (int[] route in alternatives)
        {
            int initial = route.Length >= MinimumSkippableRouteNodes && !CrossesWall(startRoomPosition, _anchors[route[1]].Pose.Origin) ? 1 : 0;
            float routeLength = 0;
            var previousWaypointRoomPosition = startRoomPosition;
            for (int routeNodeIndex = initial; routeNodeIndex < route.Length; routeNodeIndex++)
            {
                var nextWaypointRoomPosition = _anchors[route[routeNodeIndex]].Pose.Origin;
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
        var points = selected.Skip(firstRouteNodeIndex).Select(
            anchorIndex => _anchors[anchorIndex].Pose.Origin).ToList();
        if (!points[^1].IsEqualApprox(goal))
        {
            points.Add(goal);
        }

        return points;
    }

    internal bool CrossesWall(Vector3 startRoomPosition, Vector3 finish)
    {
        var origin = Plane(startRoomPosition);
        var movement = Plane(finish) - origin;
        foreach (var wall in _walls)
        {
            if (Crosses(origin, movement, wall))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsForbidden(Vector3 position)
    {
        return _forbidden.Any(
            triangle => TryHeight(triangle, position, out float height) && height <= position.Y + ForbiddenHeightTolerance);
    }

    private IEnumerable<int> NearestAnchors(Vector3 position)
    {
        return Enumerable.Range(0, _wanderCount).OrderBy(
            anchorIndex => _anchors[anchorIndex].Pose.Origin.DistanceSquaredTo(position));
    }

    private static bool TryHeight(in HeightTriangle triangle, Vector3 position, out float height)
    {
        height = position.Y;
        if (triangle.Determinant == 0)
        {
            return false;
        }

        var point = Plane(position) - Plane(triangle.Origin);
        float barycentricB = point.Cross(Plane(triangle.AC)) / triangle.Determinant;
        float barycentricC = Plane(triangle.AB).Cross(point) / triangle.Determinant;
        if (barycentricB < BarycentricMinimum || barycentricC < BarycentricMinimum || barycentricB + barycentricC > BarycentricMaximumSum)
        {
            return false;
        }

        height = triangle.Origin.Y + barycentricB * triangle.AB.Y + barycentricC * triangle.AC.Y;

        return true;
    }

    private static bool Crosses(
        Vector2 segmentStartXZ,
        Vector2 movement,
        Edge edge)
    {
        var span = edge.B - edge.A;
        float determinant = movement.Cross(span);
        if (determinant == 0)
        {
            return false;
        }

        var relative = edge.A - segmentStartXZ;
        float time = relative.Cross(span) / determinant;
        float along = relative.Cross(movement) / determinant;

        return time > 0 && time <= 1 && along is >= 0 and <= 1;
    }

    private static Vector2 Plane(Vector3 point)
    {
        return new(point.X, point.Z);
    }

    private static IEnumerable<Edge> WallEdges(CampusRoomTriangle triangle)
    {
        // Native 0x506940 picks the first horizontal edge in AB, AC, BC order.
        if (HasFlatHeight(triangle.A, triangle.B))
        {
            var firstEndpointXZ = Plane(triangle.A);
            var finish = Plane(triangle.B);
            yield return new Edge(firstEndpointXZ, finish);
        }
        else if (HasFlatHeight(triangle.A, triangle.C))
        {
            var firstEndpointXZ = Plane(triangle.A);
            var finish = Plane(triangle.C);
            yield return new Edge(firstEndpointXZ, finish);
        }
        else if (HasFlatHeight(triangle.B, triangle.C))
        {
            var firstEndpointXZ = Plane(triangle.B);
            var finish = Plane(triangle.C);
            yield return new Edge(firstEndpointXZ, finish);
        }
    }

    private static bool HasFlatHeight(Vector3 firstPoint, Vector3 secondPoint)
    {
        float difference = firstPoint.Y - secondPoint.Y;

        return Mathf.Abs(difference) <= FlatEdgeTolerance;
    }
}
