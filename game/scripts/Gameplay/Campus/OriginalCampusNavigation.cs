using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;

namespace AAReborn.Gameplay.Campus;

internal static class OriginalCampusNavigation
{
    private const int TriangleVertexCount = 3;
    private const string RouteTerminator = "-9999";

    internal static CampusRoomNavigation? Read(Room room)
    {
        if (room.Navigation.Length == 0 || Assets.Instance.ReadSharedMember(Assets.RoomArtworkPack, room.Navigation) is not { } navigationBytes)
            return null;

        XxModel navigationModel = Assets.Instance.ReadModel(navigationBytes, skipTextures: true);

        return new CampusRoomNavigation(ReadNavigationLayout(navigationModel, room.AnchorGroups, ReadRows(room.LocalRoutes).ToArray()));
    }

    private static CampusRoomNavigationData ReadNavigationLayout(XxModel model, CampusRoomAnchorGroups groups, string[][] rows)
    {
        var poses = new Dictionary<string, Transform3D>(StringComparer.OrdinalIgnoreCase);

        var frames = new Dictionary<string, CampusRoomFrame>(StringComparer.OrdinalIgnoreCase)
        {
            ["jimen"] = default,
            ["NO_jimen"] = default,
            ["kabe"] = default,
            [groups.Wander] = default,
            [groups.Exit] = default,
            [groups.Seats] = default
        };

        Visit(model.Root, Transform3D.Identity);

        void Visit(XxFrame frame, Transform3D parent)
        {
            Transform3D pose = parent * frame.Transform;

            if (poses.TryAdd(frame.Name, pose) && frames.ContainsKey(frame.Name))
                frames[frame.Name] = new CampusRoomFrame(frame, pose);

            foreach (XxFrame child in frame.Children)
                Visit(child, pose);
        }

        CampusRoomTriangle[] floor = Triangles(frames.GetValueOrDefault("jimen").Frame).ToArray();
        CampusRoomTriangle[] forbidden = Triangles(frames.GetValueOrDefault("NO_jimen").Frame).ToArray();
        CampusRoomTriangle[] walls = Triangles(frames.GetValueOrDefault("kabe").Frame).ToArray();
        // The native LO indices enumerate URO children first, then END children.
        CampusRoomAnchor[] wander = ReadAnchors(frames.GetValueOrDefault(groups.Wander));
        CampusRoomAnchor[] exits = ReadAnchors(frames.GetValueOrDefault(groups.Exit));

        return new CampusRoomNavigationData(poses, floor, forbidden, walls)
        {
            Wander = wander,
            Exits = exits,
            Seats = ReadAnchors(frames.GetValueOrDefault(groups.Seats)),
            Routes = ReadRoutes(rows, wander.Length + exits.Length)
        };
    }

    private static IEnumerable<CampusRoomTriangle> Triangles(XxFrame? frame)
    {
        // The native collider reads untransformed vertex coordinates from the first submesh.
        if (frame?.Surfaces.FirstOrDefault() is not { } surface)
            yield break;

        for (var indexBufferOffset = 0; indexBufferOffset < surface.Indices.Length; indexBufferOffset += TriangleVertexCount)
        {
            Vector3 firstVertexPosition = surface.Vertices[surface.Indices[indexBufferOffset]].Position;
            Vector3 secondVertexPosition = surface.Vertices[surface.Indices[indexBufferOffset + 1]].Position;
            Vector3 thirdVertexPosition = surface.Vertices[surface.Indices[indexBufferOffset + 2]].Position;

            yield return new CampusRoomTriangle(firstVertexPosition, secondVertexPosition, thirdVertexPosition);
        }
    }

    private static CampusRoomAnchor[] ReadAnchors(CampusRoomFrame group)
    {
        if (group.Frame is null || group.Frame.Children.Length == 0)
            return [];

        XxFrame[] children = group.Frame.Children;
        var anchors = new CampusRoomAnchor[children.Length];

        for (var index = 0; index < children.Length; index++)
        {
            XxFrame frame = children[index];
            anchors[index] = new CampusRoomAnchor(frame.Name, group.Pose * frame.Transform);
        }

        return anchors;
    }

    private static int[][] ReadRoutes(string[][] rows, int anchorCount)
    {
        if (anchorCount == 0 || (long)anchorCount * anchorCount != rows.Length)
            return [];

        var routes = new int[rows.Length][];
        int[] path = [];

        for (var routeRowIndex = 0; routeRowIndex < rows.Length; routeRowIndex++)
        {
            string[] routeTableRow = rows[routeRowIndex];
            int sourceAnchorIndex = routeRowIndex / anchorCount;
            int destination = routeRowIndex % anchorCount;
            routes[routeRowIndex] = [];

            if (sourceAnchorIndex == destination || ReadIndex(routeTableRow[0], anchorCount) != destination)
                continue;

            if (path.Length < routeTableRow.Length - 1)
                path = new int[routeTableRow.Length - 1];

            var count = 0;

            foreach (string cell in routeTableRow.AsSpan(1))
            {
                if (cell.Length == 0 || cell == RouteTerminator)
                    break;

                if (ReadIndex(cell, anchorCount) is not { } pathAnchorIndex)
                {
                    count = 0;

                    break;
                }

                path[count++] = pathAnchorIndex;
            }

            if (count >= 2 && path[0] == sourceAnchorIndex && path[count - 1] == destination)
                routes[routeRowIndex] = path[..count];
        }

        return routes;
    }

    private static int? ReadIndex(string text, int anchorCount) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int anchorIndex) && (uint)anchorIndex < anchorCount ? anchorIndex : null;

    private readonly record struct CampusRoomFrame(XxFrame Frame, Transform3D Pose);
}