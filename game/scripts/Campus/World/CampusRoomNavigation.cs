using System.Globalization;
using Godot;

internal sealed class CampusRoomNavigation
{
    private const float FloorProbeHeight = 35;
    private const float FloorSampleSpacing = 3;
    private const float DoorwayStep = 14;
    private const float FlatEdgeTolerance = 0.0001f;

    private readonly record struct Triangle(Vector3 A, Vector3 B, Vector3 C);
    private readonly record struct Edge(Vector2 A, Vector2 B);
    private readonly record struct Anchor(string Name, Transform3D Pose);

    private readonly Triangle[] _floor;
    private readonly Triangle[] _forbidden;
    private readonly Edge[] _walls;
    private readonly Edge[] _forbiddenEdges;
    private readonly Anchor[] _anchors;
    private readonly Dictionary<string, Transform3D> _framePoses;
    private readonly int[][] _routes;
    private readonly int _wanderCount;

    internal CampusRoomNavigation(
        XxModel model,
        string wanderGroup,
        string exitGroup,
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
        _floor = Triangles(frames.GetValueOrDefault("jimen").Frame).ToArray();
        _forbidden = Triangles(frames.GetValueOrDefault("NO_jimen").Frame).ToArray();
        _walls = Triangles(frames.GetValueOrDefault("kabe").Frame).SelectMany(WallEdges).ToArray();
        _forbiddenEdges = _forbidden.SelectMany(
            triangle => new Edge[]
        {
            new(Plane(triangle.A), Plane(triangle.B)), new(Plane(triangle.B), Plane(triangle.C)),
            new(Plane(triangle.C), Plane(triangle.A)),
        }).ToArray();

        // The native LO indices enumerate URO children first, then END children.
        var wander = ReadAnchors(frames.GetValueOrDefault(wanderGroup)).ToArray();
        _wanderCount = wander.Length;
        _anchors = wander.Concat(ReadAnchors(frames.GetValueOrDefault(exitGroup))).ToArray();
        _routes = ReadRoutes(routes, _anchors.Length);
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

    internal IReadOnlyList<Vector3> PathTo(Vector3 start, Vector3 goal)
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

        if (SegmentIsWalkable(start, goal))
        {
            return [goal];
        }

        if (_routes.Length == 0)
        {
            return [];
        }

        var sources = NearestAnchors(start).Where(
            index => SegmentIsWalkable(start, _anchors[index].Pose.Origin)).ToArray();
        IReadOnlyList<Vector3> shortest = [];
        float shortestLength = float.PositiveInfinity;
        foreach (int destination in NearestAnchors(goal))
        {
            if (!SegmentIsWalkable(_anchors[destination].Pose.Origin, goal))
            {
                continue;
            }

            foreach (int source in sources)
            {
                int[] route = source == destination ? [source] : _routes[source * _anchors.Length + destination];
                if (route.Length == 0)
                {
                    continue;
                }

                var path = new List<Vector3>(route.Length + 1);
                var previous = start;
                float length = 0;
                foreach (int index in route)
                {
                    var next = _anchors[index].Pose.Origin;
                    if (!TryFloorHeight(next, out height))
                    {
                        break;
                    }

                    next.Y = height;
                    if (!SegmentIsWalkable(previous, next))
                    {
                        break;
                    }

                    length += previous.DistanceTo(next);
                    if (length >= shortestLength)
                    {
                        break;
                    }

                    path.Add(next);
                    previous = next;
                }
                if (path.Count != route.Length)
                {
                    continue;
                }

                length += previous.DistanceTo(goal);
                if (length >= shortestLength)
                {
                    continue;
                }

                if (!previous.IsEqualApprox(goal))
                {
                    path.Add(goal);
                }

                shortestLength = length;
                shortest = path;
            }
        }

        return shortest;
    }

    internal Vector3? DoorInterior(Transform3D door)
    {
        var forward = door.Basis.Z;
        forward.Y = 0;
        forward = forward.Normalized();
        for (int step = 0; step <= 6; step++)
        {
            if (TryDoorLeg(door.Origin, door.Origin + forward * (DoorwayStep + step)) is { } point)
            {
                return point;
            }
        }

        // Larger rooms can place the reciprocal doorway farther from the first walkable area.
        // Try the connected authored waypoints before using a shorter or longer straight approach.
        int source = Array.FindIndex(
            _anchors,
            anchor => anchor.Pose == door);
        if (source >= 0 && _routes.Length > 0)
        {
            foreach (int destination in NearestAnchors(door.Origin))
            {
                if (_routes[source * _anchors.Length + destination].Length == 2 &&
                    TryDoorLeg(door.Origin, _anchors[destination].Pose.Origin) is { } connected)
                {
                    return connected;
                }
            }
        }

        for (float step = DoorwayStep - 1; step >= 1; step--)
        {
            if (TryDoorLeg(door.Origin, door.Origin + forward * step) is { } closer)
            {
                return closer;
            }
        }

        for (float step = DoorwayStep + 9; step <= DoorwayStep * 6; step += 3)
        {
            if (TryDoorLeg(door.Origin, door.Origin + forward * step) is { } farther)
            {
                return farther;
            }
        }

        foreach (int destination in NearestAnchors(door.Origin).Where(
            index => index < _wanderCount))
        {
            if (TryDoorLeg(door.Origin, _anchors[destination].Pose.Origin) is { } nearby)
            {
                return nearby;
            }
        }

        return null;
    }

    private Vector3? TryDoorLeg(Vector3 anchor, Vector3 point)
    {
        if (!TryFloorHeight(point, out float height))
        {
            return null;
        }

        point.Y = height;

        return !IsForbidden(point) && SegmentIsWalkable(anchor, point, doorway: true) ? point : null;
    }

    private bool SegmentIsWalkable(Vector3 start, Vector3 finish, bool doorway = false)
    {
        var origin = Plane(start);
        var movement = Plane(finish) - origin;
        foreach (var wall in _walls)
        {
            if (Crosses(
                origin,
                movement,
                wall,
                false))
            {
                return false;
            }
        }

        if (!doorway)
        {
            foreach (var edge in _forbiddenEdges)
            {
                if (Crosses(
                    origin,
                    movement,
                    edge,
                    true))
                {
                    return false;
                }
            }
        }

        int samples = Math.Max(1, Mathf.CeilToInt(movement.Length() / FloorSampleSpacing));
        for (int sample = 1; sample <= samples; sample++)
        {
            var position = start.Lerp(finish, (float)sample / samples);
            if (!TryFloorHeight(position, out float height))
            {
                return false;
            }

            position.Y = height;
            if (!doorway && IsForbidden(position))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsForbidden(Vector3 position)
    {
        return _forbidden.Any(
            triangle => TryHeight(triangle, position, out float height) && height <= position.Y + 0.005f);
    }

    private IEnumerable<int> NearestAnchors(Vector3 position)
    {
        return Enumerable.Range(0, _anchors.Length).OrderBy(
            index => _anchors[index].Pose.Origin.DistanceSquaredTo(position));
    }

    private static bool TryHeight(Triangle triangle, Vector3 position, out float height)
    {
        var a = Plane(triangle.A);
        var ab = Plane(triangle.B) - a;
        var ac = Plane(triangle.C) - a;
        var point = Plane(position) - a;
        float determinant = ab.Cross(ac);
        height = position.Y;
        if (determinant == 0)
        {
            return false;
        }

        float b = point.Cross(ac) / determinant;
        float c = ab.Cross(point) / determinant;
        if (b < -1e-5f || c < -1e-5f || b + c > 1.00001f)
        {
            return false;
        }

        height = triangle.A.Y + b * (triangle.B.Y - triangle.A.Y) + c * (triangle.C.Y - triangle.A.Y);

        return true;
    }

    private static bool Crosses(
        Vector2 start,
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

        var relative = edge.A - start;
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
        if (Mathf.Abs(triangle.A.Y - triangle.B.Y) <= FlatEdgeTolerance)
        {
            yield return new Edge(Plane(triangle.A), Plane(triangle.B));
        }
        else if (Mathf.Abs(triangle.A.Y - triangle.C.Y) <= FlatEdgeTolerance)
        {
            yield return new Edge(Plane(triangle.A), Plane(triangle.C));
        }
        else if (Mathf.Abs(triangle.B.Y - triangle.C.Y) <= FlatEdgeTolerance)
        {
            yield return new Edge(Plane(triangle.B), Plane(triangle.C));
        }
    }

    private static IEnumerable<Triangle> Triangles(XxFrame? frame)
    {
        // The native collider reads untransformed vertex coordinates from the first submesh.
        if (frame?.Surfaces.FirstOrDefault() is not { } surface)
        {
            yield break;
        }

        for (int index = 0; index < surface.Indices.Length; index += 3)
        {
            yield return new Triangle(surface.Vertices[surface.Indices[index]].Position,
                surface.Vertices[surface.Indices[index + 1]].Position, surface.Vertices[surface.Indices[index + 2]].Position);
        }
    }

    private static IEnumerable<Anchor> ReadAnchors((XxFrame Frame, Transform3D Pose) group)
    {
        return group.Frame is null ? [] : group.Frame.Children.Select(
            frame => new Anchor(frame.Name, group.Pose * frame.Transform));
    }

    private static IEnumerable<(XxFrame Frame, Transform3D Pose)> Frames(XxFrame frame, Transform3D parent)
    {
        var pose = parent * frame.Transform;
        yield return (frame, pose);
        foreach (var child in frame.Children)
        {
            foreach (var entry in Frames(child, pose))
            {
                yield return entry;
            }
        }
    }

    private static int[][] ReadRoutes(string[][] rows, int count)
    {
        if (count == 0 || (long)count * count != rows.Length)
        {
            return [];
        }

        var routes = new int[rows.Length][];
        for (int index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            int source = index / count;
            int destination = index % count;
            routes[index] = [];
            if (source == destination || !ReadIndex(row[0], count, out int leading) || leading != destination)
            {
                continue;
            }

            var path = new List<int>(row.Length - 1);
            foreach (var cell in row.Skip(1))
            {
                if (cell.Length == 0 || cell == "-9999")
                {
                    break;
                }

                if (!ReadIndex(cell, count, out int node))
                {
                    path.Clear();
                    break;
                }
                path.Add(node);
            }
            if (path.Count >= 2 && path[0] == source && path[^1] == destination)
            {
                routes[index] = path.ToArray();
            }
        }

        return routes;
    }

    private static bool ReadIndex(string text, int count, out int index)
    {
        return int.TryParse(
            text,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out index) && (uint)index < count;
    }
}
