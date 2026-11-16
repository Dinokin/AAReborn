using System.Globalization;
using Godot;

internal readonly record struct CampusRoomFrame(XxFrame Frame, Transform3D Pose);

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
        var floorFrame = frames.GetValueOrDefault("jimen").Frame;
        _floor = Triangles(floorFrame).ToArray();
        var forbiddenFrame = frames.GetValueOrDefault("NO_jimen").Frame;
        _forbidden = Triangles(forbiddenFrame).ToArray();
        var wallFrame = frames.GetValueOrDefault("kabe").Frame;
        _walls = Triangles(wallFrame).SelectMany(
            WallEdges).ToArray();

        // The native LO indices enumerate URO children first, then END children.
        var wanderFrame = frames.GetValueOrDefault(wanderGroup);
        var wander = ReadAnchors(wanderFrame).ToArray();
        _wanderCount = wander.Length;
        var arrivalAnchors = wander;
        var exitFrame = frames.GetValueOrDefault(exitGroup);
        var exitAnchors = ReadAnchors(exitFrame);
        _anchors = arrivalAnchors.Concat(exitAnchors).ToArray();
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

    internal IReadOnlyList<Vector3> PathTo(Vector3 start, Vector3 goal, string? anchorName = null)
    {
        int destination = Array.FindIndex(
            _anchors,
            anchor => anchorName is null ? anchor.Pose.Origin.IsEqualApprox(goal) : string.Equals(anchor.Name, anchorName, StringComparison.OrdinalIgnoreCase));
        if (destination < 0 && anchorName is null)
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

        if (!CrossesWall(start, goal))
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
                index => index < _wanderCount).ToArray();
            destination = Array.FindIndex(
                nearest,
                index => !CrossesWall(_anchors[index].Pose.Origin, goal));
            destination = destination >= 0 ? nearest[destination] : nearest.FirstOrDefault(-1);
            if (destination < 0)
            {
                return [];
            }
        }

        var alternatives = new List<int[]>();
        for (int source = 0; source < _anchors.Length; source++)
        {
            int[] route = _routes[source * _anchors.Length + destination];
            if (route.Length > 0)
            {
                alternatives.Add(route);
            }
        }

        var visible = alternatives.Where(
            route => !CrossesWall(start, _anchors[route[0]].Pose.Origin)).ToList();
        if (visible.Count > 0)
        {
            alternatives = visible;
        }
        if (alternatives.Count == 0)
        {
            return [];
        }

        int[] selected = alternatives[0];
        int first = 0;
        float shortestLength = float.PositiveInfinity;
        foreach (int[] route in alternatives)
        {
            int initial = route.Length >= MinimumSkippableRouteNodes && !CrossesWall(start, _anchors[route[1]].Pose.Origin) ? 1 : 0;
            float length = 0;
            var previous = start;
            for (int index = initial; index < route.Length; index++)
            {
                var next = _anchors[route[index]].Pose.Origin;
                length += previous.DistanceTo(next);
                previous = next;
            }
            if (length < shortestLength)
            {
                shortestLength = length;
                selected = route;
                first = initial;
            }
        }
        var points = selected.Skip(first).Select(
            index => _anchors[index].Pose.Origin).ToList();
        if (!points[^1].IsEqualApprox(goal))
        {
            points.Add(goal);
        }

        return points;
    }

    internal bool CrossesWall(Vector3 start, Vector3 finish)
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
        if (b < BarycentricMinimum || c < BarycentricMinimum || b + c > BarycentricMaximumSum)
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
        if (HasFlatHeight(triangle.A, triangle.B))
        {
            var start = Plane(triangle.A);
            var finish = Plane(triangle.B);
            yield return new Edge(start, finish);
        }
        else if (HasFlatHeight(triangle.A, triangle.C))
        {
            var start = Plane(triangle.A);
            var finish = Plane(triangle.C);
            yield return new Edge(start, finish);
        }
        else if (HasFlatHeight(triangle.B, triangle.C))
        {
            var start = Plane(triangle.B);
            var finish = Plane(triangle.C);
            yield return new Edge(start, finish);
        }
    }

    private static bool HasFlatHeight(Vector3 first, Vector3 second)
    {
        float difference = first.Y - second.Y;

        return Mathf.Abs(difference) <= FlatEdgeTolerance;
    }

    private static IEnumerable<Triangle> Triangles(XxFrame? frame)
    {
        // The native collider reads untransformed vertex coordinates from the first submesh.
        if (frame?.Surfaces.FirstOrDefault() is not { } surface)
        {
            yield break;
        }

        for (int index = 0; index < surface.Indices.Length; index += TriangleVertexCount)
        {
            var a = surface.Vertices[surface.Indices[index]].Position;
            var b = surface.Vertices[surface.Indices[index + 1]].Position;
            var c = surface.Vertices[surface.Indices[index + 2]].Position;
            yield return new Triangle(a, b, c);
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

    private static IEnumerable<CampusRoomFrame> Frames(XxFrame frame, Transform3D parent)
    {
        var pose = parent * frame.Transform;
        yield return new(frame, pose);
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

            int computedCapacity2 = row.Length - 1;
            var path = new List<int>(computedCapacity2);
            foreach (var cell in row.Skip(1))
            {
                if (cell.Length == 0 || cell == RouteTerminator)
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
