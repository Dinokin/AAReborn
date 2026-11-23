using System.Globalization;
using Godot;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusRoomFrame(XxFrame Frame, Transform3D Pose);

internal readonly record struct CampusRoomAnchorGroups(string Wander, string Exit, string Seats);

internal sealed class CampusRoomNavigation
{
    private const float FloorProbeHeight = 35;
    private const float FlatEdgeTolerance = 0.0001f;
    private const int MinimumSkippableRouteNodes = 3;
    private const float ForbiddenHeightTolerance = 0.005f;
    private const float BarycentricMinimum = -1e-5f;
    private const float BarycentricMaximumSum = 1.00001f;
    private const int TriangleVertexCount = 3;
    private const string RouteTerminator = "-9999";

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C);
    private readonly record struct Edge(Vector2 A, Vector2 B);
    private readonly record struct Anchor(string Name, Transform3D Pose);

    private readonly Triangle[] _floor;
    private readonly Triangle[] _forbidden;
    private readonly Edge[] _walls;
    private readonly Anchor[] _anchors;
    private readonly Anchor[] _seats;
    private readonly Dictionary<string, Transform3D> _framePoses;
    private readonly int[][] _routes;
    private readonly int _wanderCount;

    internal CampusRoomNavigation(
        XxModel model,
        CampusRoomAnchorGroups groups,
        string[][] routes)
    {
        var frames = Frames(model.Root, Transform3D.Identity)
            .GroupBy(
                frame => frame.Frame.Name,
                StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.First(),
                StringComparer.OrdinalIgnoreCase);
        _framePoses = frames.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Pose,
            StringComparer.OrdinalIgnoreCase);
        var floorFrame = frames.GetValueOrDefault("jimen").Frame;
        _floor = Triangles(floorFrame).ToArray();
        var forbiddenFrame = frames.GetValueOrDefault("NO_jimen").Frame;
        _forbidden = Triangles(forbiddenFrame).ToArray();
        var wallFrame = frames.GetValueOrDefault("kabe").Frame;
        _walls = Triangles(wallFrame).SelectMany(
            WallEdges).ToArray();

        // The native LO indices enumerate URO children first, then END children.
        var wanderFrame = frames.GetValueOrDefault(groups.Wander);
        var wander = ReadAnchors(wanderFrame).ToArray();
        _wanderCount = wander.Length;
        var arrivalAnchors = wander;
        var exitFrame = frames.GetValueOrDefault(groups.Exit);
        var exitAnchors = ReadAnchors(exitFrame);
        _anchors = arrivalAnchors.Concat(exitAnchors).ToArray();
        _seats = ReadAnchors(frames.GetValueOrDefault(groups.Seats)).ToArray();
        _routes = ReadRoutes(routes, _anchors.Length);
    }

    internal Transform3D? SeatPose(int seat)
    {
        return (uint)seat < _seats.Length ? _seats[seat].Pose : null;
    }

    internal IEnumerable<Transform3D> WanderPoints
    {
        get
        {
            return _anchors.Take(_wanderCount).Select(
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
        foreach (var triangle in _floor)
        {
            if (TryHeight(triangle, position, out height) && height <= position.Y + FloorProbeHeight)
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
            var nearest = NearestAnchors(goal).Where(
                anchorIndex => anchorIndex < _wanderCount).ToArray();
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

        var visible = alternatives.Where(
            route => !CrossesWall(startRoomPosition, _anchors[route[0]].Pose.Origin)).ToList();
        if (visible.Count > 0)
        {
            alternatives = visible;
        }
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
            if (Crosses(
                origin,
                movement,
                wall,
                false))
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
        return Enumerable.Range(0, _anchors.Length).OrderBy(
            anchorIndex => _anchors[anchorIndex].Pose.Origin.DistanceSquaredTo(position));
    }

    private static bool TryHeight(Triangle triangle, Vector3 position, out float height)
    {
        var firstVertexXZ = Plane(triangle.A);
        var ab = Plane(triangle.B) - firstVertexXZ;
        var ac = Plane(triangle.C) - firstVertexXZ;
        var point = Plane(position) - firstVertexXZ;
        float determinant = ab.Cross(ac);
        height = position.Y;
        if (determinant == 0)
        {
            return false;
        }

        float barycentricB = point.Cross(ac) / determinant;
        float barycentricC = ab.Cross(point) / determinant;
        if (barycentricB < BarycentricMinimum || barycentricC < BarycentricMinimum || barycentricB + barycentricC > BarycentricMaximumSum)
        {
            return false;
        }

        height = triangle.A.Y + barycentricB * (triangle.B.Y - triangle.A.Y) + barycentricC * (triangle.C.Y - triangle.A.Y);

        return true;
    }

    private static bool Crosses(
        Vector2 segmentStartXZ,
        Vector2 movement,
        Edge edge,
        bool includeStart)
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

        return (includeStart ? time >= 0 : time > 0) && time <= 1 && along is >= 0 and <= 1;
    }

    private static Vector2 Plane(Vector3 point)
    {
        return new(point.X, point.Z);
    }

    private static IEnumerable<Edge> WallEdges(Triangle triangle)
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

    private static IEnumerable<Triangle> Triangles(XxFrame? frame)
    {
        // The native collider reads untransformed vertex coordinates from the first submesh.
        if (frame?.Surfaces.FirstOrDefault() is not { } surface)
        {
            yield break;
        }

        for (int indexBufferOffset = 0; indexBufferOffset < surface.Indices.Length; indexBufferOffset += TriangleVertexCount)
        {
            var firstVertexPosition = surface.Vertices[surface.Indices[indexBufferOffset]].Position;
            var secondVertexPosition = surface.Vertices[surface.Indices[indexBufferOffset + 1]].Position;
            var thirdVertexPosition = surface.Vertices[surface.Indices[indexBufferOffset + 2]].Position;
            yield return new Triangle(firstVertexPosition, secondVertexPosition, thirdVertexPosition);
        }
    }

    private static IEnumerable<Anchor> ReadAnchors(CampusRoomFrame group)
    {
        return group.Frame is null ? [] : group.Frame.Children.Select(
            frame =>
            {
                string name = frame.Name;
                var pose = group.Pose * frame.Transform;

                return new Anchor(name, pose);
            });
    }

    private static IEnumerable<CampusRoomFrame> Frames(XxFrame frame, Transform3D parentModelTransform)
    {
        var pose = parentModelTransform * frame.Transform;
        yield return new(frame, pose);
        foreach (var childFrame in frame.Children)
        {
            foreach (var descendantFramePose in Frames(childFrame, pose))
            {
                yield return descendantFramePose;
            }
        }
    }

    private static int[][] ReadRoutes(string[][] rows, int anchorCount)
    {
        if (anchorCount == 0 || (long)anchorCount * anchorCount != rows.Length)
        {
            return [];
        }

        var routes = new int[rows.Length][];
        for (int routeRowIndex = 0; routeRowIndex < rows.Length; routeRowIndex++)
        {
            var routeTableRow = rows[routeRowIndex];
            int sourceAnchorIndex = routeRowIndex / anchorCount;
            int destination = routeRowIndex % anchorCount;
            routes[routeRowIndex] = [];
            if (sourceAnchorIndex == destination || !ReadIndex(routeTableRow[0], anchorCount, out int leading) || leading != destination)
            {
                continue;
            }

            int pathCapacity = routeTableRow.Length - 1;
            var path = new List<int>(pathCapacity);
            foreach (var cell in routeTableRow.Skip(1))
            {
                if (cell.Length == 0 || cell == RouteTerminator)
                {
                    break;
                }

                if (!ReadIndex(cell, anchorCount, out int pathAnchorIndex))
                {
                    path.Clear();
                    break;
                }
                path.Add(pathAnchorIndex);
            }
            if (path.Count >= 2 && path[0] == sourceAnchorIndex && path[^1] == destination)
            {
                routes[routeRowIndex] = path.ToArray();
            }
        }

        return routes;
    }

    private static bool ReadIndex(string text, int anchorCount, out int anchorIndex)
    {
        return int.TryParse(
            text,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out anchorIndex) && (uint)anchorIndex < anchorCount;
    }
}
