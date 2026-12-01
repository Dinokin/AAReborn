using System.Globalization;
using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Gameplay.Campus;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Content.Original;

internal sealed class OriginalCampusRooms
{
    internal const float RoomCameraNear = 0.5f;
    internal static readonly Vector2I FrameSize = new(1280, 720);

    internal readonly record struct RoomCameraFrame
    {
        private readonly Transform3D _inverse;
        private readonly float _halfHeightScale;
        private static readonly Vector2 SpawnFocus = new(0.52f, 0.73f);
        internal Transform3D Transform
        {
            get;
        }
        internal float Fov
        {
            get;
        }

        internal RoomCameraFrame(float[] camera)
        {
            var xRotation = new Basis(Vector3.Right, Mathf.DegToRad(camera[4]));
            var yRotation = new Basis(Vector3.Up, Mathf.DegToRad(camera[5]));
            var zRotation = new Basis(Vector3.Back, Mathf.DegToRad(camera[6]));
            Transform = new(zRotation * yRotation * xRotation, new Vector3(camera[1], camera[2], camera[3]));
            Fov = Mathf.RadToDeg(camera[0]);
            _inverse = Transform.AffineInverse();
            _halfHeightScale = Mathf.Tan(Mathf.DegToRad(Fov) * 0.5f);
        }

        internal float SpawnDistance(Transform3D pose)
        {
            return Project(_inverse * pose.Origin, _halfHeightScale).DistanceSquaredTo(SpawnFocus);
        }

        internal static Vector2 Project(Transform3D frame, float fov, Vector3 world)
        {
            return Project(frame.AffineInverse() * world, Mathf.Tan(Mathf.DegToRad(fov) * 0.5f));
        }

        private static Vector2 Project(Vector3 local, float halfHeightScale)
        {
            if (local.Z >= -RoomCameraNear)
                return new Vector2(float.PositiveInfinity, float.PositiveInfinity);

            float halfHeight = -local.Z * halfHeightScale;
            float halfWidth = halfHeight * FrameSize.X / FrameSize.Y;

            return new(0.5f + local.X / (2 * halfWidth), 0.5f - local.Y / (2 * halfHeight));
        }
    }

    internal Transform3D? KaraokeSeat(int chair)
    {
        return Navigation((int)CampusRoom.Karaoke) is { } navigation && navigation.TryAnchor($"MP40_isu_GC_{chair:00}", out var pose) ? pose : null;
    }

    internal IReadOnlyList<Transform3D> ClassmateSpawns(int roomId)
    {
        if (!Rooms.TryGetValue(roomId, out var room) || Navigation(roomId) is not { } navigation)
            return [];

        var camera = new RoomCameraFrame(room.Camera);

        return navigation.WalkableWanderPoints().OrderBy(camera.SpawnDistance).Select(CampusRoomRoutes.Upright).ToArray();
    }

    internal Transform3D? ArrivalSpawn(int room, int previousRoom, Transform3D previousSpawn, string? crossing)
    {
        var navigation = Navigation(room);
        if (crossing is not null)
            return Routes.Reciprocal(previousRoom, room, crossing) is { } anchor ? CampusRoomRoutes.Upright(anchor) : null;

        if (room == previousRoom)
            return previousSpawn;

        if (navigation is null)
            return Transform3D.Identity;

        // This authored anchor matches the player's feet in the morning station capture.
        if (room == (int)CampusRoom.Station && previousRoom < 0 && navigation.TryAnchor("MP39_URO_GC_07", out var stationArrival))
            return CampusRoomRoutes.Upright(stationArrival);

        var camera = new RoomCameraFrame(Rooms[room].Camera);
        var spawn = navigation.WanderPoints.OrderBy(camera.SpawnDistance).FirstOrDefault(Transform3D.Identity);

        return CampusRoomRoutes.Upright(spawn);
    }

    private const string Tables = "jg2p00_00_00";
    internal const string Artwork = "jg2p08_00_00";
    private const int FirstPrivateBackdropRoom = 45;
    private const int LastPrivateBackdropRoom = 52;
    private const int ShiftJisCodePage = 932;
    private const int CameraValueCount = 7;
    private const int BackdropValueCount = 5;
    private const int HotspotMinimumColumns = 8;
    private const int HotspotBoundsCount = 4;
    private const int HotspotHintColumn = 8;
    private const int HotspotHintValueCount = 2;
    private const int RoomRegistrationColumns = 5;
    private const int SeatGroupRowOffset = 3;
    private const string StatueFrame = "MP_jizou_00";
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    internal enum BackdropMode
    {
        Base = 0,
        Additive = 1,
        Foreground = 3,
    }

    private enum HotspotKind
    {
        Door = 0,
        Statue = 1,
        Clothes = 2,
        SpecialDoor = 5,
        ClubChange = 6,
    }

    internal sealed record Backdrop(string File, Rect2 Bounds, BackdropMode Mode);

    internal sealed record Door(CampusRoomDoor Route, Rect2 Bounds, Vector2? HintPosition);

    internal sealed record Hotspot(Rect2 Bounds, Vector2 HintPosition, string Anchor);
    internal sealed record Clothes(
        Rect2 Bounds,
        string Anchor,
        Vector2 HintPosition,
        int Gender);
    internal sealed record Room(
        Backdrop[] Backdrops,
        string Model,
        string Navigation,
        CampusRoomAnchorGroups AnchorGroups,
        string LocalRoutes,
        float[] Camera,
        Door[] Doors,
        CampusRoomRouteData Routes,
        Hotspot? Statue,
        Clothes? Clothes)
    {
        internal Hotspot? ClubChange
        {
            get; init;
        }
    }

    private Dictionary<int, Room>? _rooms;
    private CampusRoomRoutes? _routes;
    private readonly Dictionary<int, CampusRoomNavigation?> _navigation = [];

    internal Dictionary<int, Room> Rooms
    {
        get
        {
            return _rooms ??= ReadRooms();
        }
    }

    internal CampusRoomRoutes Routes
    {
        get
        {
            return _routes ??= new(room => Rooms.GetValueOrDefault(room)?.Routes, Navigation, ReadRoomRoutes, ReadDismissalRooms);
        }
    }

    internal void InstallInitial(Dictionary<int, Room>? rooms, Dictionary<int, CampusRoomNavigation>? arrivals)
    {
        _rooms ??= rooms;
        if (arrivals is null)
            return;

        foreach (var (roomId, navigation) in arrivals)
            _navigation.TryAdd(roomId, navigation);
    }

    internal bool HasNavigation(int roomId)
    {
        return _navigation.ContainsKey(roomId);
    }

    internal void InstallNavigation(int roomId, CampusRoomNavigation navigation)
    {
        _navigation.TryAdd(roomId, navigation);
    }

    internal void ClearNavigation()
    {
        _navigation.Clear();
    }

    internal static Dictionary<int, Room> ReadRooms()
    {
        var rooms = new Dictionary<int, Room>();
        var cameras = ReadRows("cam.lst").ToArray();
        Span<float> camera = stackalloc float[CameraValueCount];
        Span<float> bounds = stackalloc float[HotspotBoundsCount];
        Span<float> label = stackalloc float[HotspotHintValueCount];
        foreach (var registration in ReadRows("js_map_00_00_00.lst"))
        {
            if (registration.Length < RoomRegistrationColumns || !int.TryParse(registration[0], out int roomId) ||
                roomId is < 0 or > (int)CampusRoom.Karaoke || roomId >= cameras.Length)
            {
                continue;
            }

            var rows = ReadRows(registration[2]).ToArray();
            int end2DRowIndex = -1;
            int end3DRowIndex = -1;
            for (int row = 0; row < rows.Length; row++)
            {
                if (end2DRowIndex < 0 && rows[row][0] == "END_2D")
                    end2DRowIndex = row;
                else if (end3DRowIndex < 0 && rows[row][0] == "END_3D")
                    end3DRowIndex = row;

                if (end2DRowIndex >= 0 && end3DRowIndex >= 0)
                    break;
            }
            if (end2DRowIndex < 1 || end3DRowIndex != end2DRowIndex + 2 ||
                !ReadNumbers(cameras[roomId], 0, camera) || camera[0] is <= 0 or >= Mathf.Pi)
            {
                continue;
            }

            var backdrops = new List<Backdrop>();
            bool hasBase = false;
            for (int row = 0; row < end2DRowIndex; row++)
            {
                if (ReadBackdrop(rows[row]) is not { } backdrop)
                    continue;

                backdrops.Add(backdrop);
                hasBase |= backdrop.Mode == BackdropMode.Base;
            }
            if (!hasBase)
                continue;

            var carriers = rows[end2DRowIndex + 1];
            var doors = new List<Door>();
            Hotspot? statue = null;
            Clothes? clothes = null;
            Hotspot? clubChange = null;
            string hotspotTableFile = registration[1] + "_2D.lst";
            foreach (var hotspotRow in ReadRows(hotspotTableFile))
            {
                if (hotspotRow.Length < HotspotMinimumColumns || !ReadNumbers(hotspotRow, 1, bounds) ||
                    bounds[2] <= bounds[0] || bounds[3] <= bounds[1])
                {
                    continue;
                }

                float hotspotX = bounds[0];
                float hotspotY = bounds[1];
                float hotspotWidth = bounds[2] - bounds[0];
                float hotspotHeight = bounds[3] - bounds[1];
                var area = new Rect2(
                    hotspotX,
                    hotspotY,
                    hotspotWidth,
                    hotspotHeight);
                Vector2? hint = ReadNumbers(hotspotRow, HotspotHintColumn, label) ? new Vector2(label[0], label[1]) : null;
                HotspotKind? kind = hotspotRow[0] switch
                {
                    "0" => HotspotKind.Door,
                    "1" => HotspotKind.Statue,
                    "2" => HotspotKind.Clothes,
                    "5" => HotspotKind.SpecialDoor,
                    "6" => HotspotKind.ClubChange,
                    _ => null,
                };
                switch (kind)
                {
                    case HotspotKind.Door when CampusRoomId.TryRead(hotspotRow[7], out int destination):
                        AddDoorRow(destination, requiresFollower: false);
                        break;
                    case HotspotKind.SpecialDoor when int.TryParse(hotspotRow[7], out int privateDestination) && privateDestination is >= FirstPrivateBackdropRoom and <= LastPrivateBackdropRoom:
                        AddDoorRow(privateDestination, requiresFollower: true);
                        break;
                    case HotspotKind.Statue when hotspotRow[5].Equals(StatueFrame, StringComparison.OrdinalIgnoreCase) && hint is { } position:
                        statue = new Hotspot(area, position, StatueFrame);
                        break;
                    case HotspotKind.Clothes when hint is { } clothesPosition && int.TryParse(hotspotRow[7], out int gender):
                        clothes = new Clothes(
                            area,
                            hotspotRow[5],
                            clothesPosition,
                            gender);
                        break;
                    case HotspotKind.ClubChange when hint is { } clubPosition:
                        clubChange = new(area, clubPosition, hotspotRow[5]);
                        break;
                    case HotspotKind.Door:
                    case HotspotKind.SpecialDoor:
                    case HotspotKind.Statue:
                    case HotspotKind.Clothes:
                    case HotspotKind.ClubChange:
                    case null:
                        break;
                }

                void AddDoorRow(int destination, bool requiresFollower)
                {
                    string[] anchors = hotspotRow[5..7].Where(
                        name => name.Length > 0 && name != "-1").ToArray();
                    doors.Add(new(new(destination, anchors, requiresFollower), area, hint));
                }
            }
            string model = MemberName(carriers, 0);
            string navigation = MemberName(carriers, 1);
            string wanderGroup = "";
            if (roomId == (int)CampusRoom.Karaoke)
            {
                wanderGroup = "MP40_isu_GP_00";
            }
            else if (end3DRowIndex + 2 < rows.Length)
            {
                wanderGroup = rows[end3DRowIndex + 2][0];
            }

            string exitGroup = "";
            if (end3DRowIndex + 1 < rows.Length)
            {
                exitGroup = rows[end3DRowIndex + 1][0];
            }

            string seatGroup = end3DRowIndex + SeatGroupRowOffset < rows.Length ? rows[end3DRowIndex + SeatGroupRowOffset][0] : "";
            int[] exits = doors
                .Where(
                    door => !door.Route.RequiresFollower)
                .Select(
                    door => door.Route.Destination)
                .Distinct()
                .ToArray();
            var room = new Room(
                backdrops.ToArray(),
                model,
                navigation,
                new(wanderGroup, exitGroup, seatGroup),
                registration[4],
                camera.ToArray(),
                doors.ToArray(),
                new(registration[3], exits, doors.Select(door => door.Route).ToArray()),
                statue,
                clothes)
            {
                ClubChange = clubChange
            };
            rooms.TryAdd(roomId, room);
        }

        return rooms;
    }

    internal static IEnumerable<Backdrop> ReadPrivateBackdrops(int destination)
    {
        // MP43..52 have no navigation carriers between END_2D and END_3D.
        bool home = destination is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome;
        if (!home && destination is < FirstPrivateBackdropRoom or > LastPrivateBackdropRoom)
            yield break;

        var registration = ReadRows("js_map_00_00_00.lst").FirstOrDefault(MatchesRoom);
        if (registration is null)
            yield break;

        foreach (var row in ReadRows(registration[2]))
        {
            if (row[0] == "END_2D")
                yield break;

            if (ReadBackdrop(row) is { } backdrop)
                yield return backdrop;
        }

        bool MatchesRoom(string[] row)
        {
            return row.Length >= 3 && int.TryParse(row[0], out int roomId) && roomId == destination;
        }
    }

    private static Backdrop? ReadBackdrop(string[] row)
    {
        Span<float> values = stackalloc float[BackdropValueCount];
        if (!ReadNumbers(row, 1, values) || values[0] <= 0 || values[1] <= 0 ||
            values[4] is not ((int)BackdropMode.Base or (int)BackdropMode.Additive or (int)BackdropMode.Foreground))
        {
            return null;
        }

        return new(row[0], new(values[2], values[3], values[0], values[1]), (BackdropMode)(int)values[4]);
    }

    private static string MemberName(string[] row, int columnIndex)
    {
        return columnIndex < row.Length && row[columnIndex] != "-1" ? row[columnIndex] : "";
    }

    private static IEnumerable<string[]> ReadRows(string file)
    {
        var bytes = Assets.Instance.ReadMember(Tables, file);

        return bytes is null ? [] : SplitRows(ShiftJis.GetString(bytes));
    }

    private static IEnumerable<string[]> SplitRows(string table)
    {
        int start = 0;
        while (start < table.Length)
        {
            int newline = table.IndexOf('\n', start);
            int end = newline < 0 ? table.Length : newline;
            if (end != start)
                yield return table.AsSpan(start, end - start).TrimEnd('\r').ToString().Split('\t');

            start = end + 1;
        }
    }

    private static Dictionary<int, int> ReadDismissalRooms()
    {
        // 4EAD00 builds the room-indexed GetOut vector used by 5A85D0.
        var rooms = new Dictionary<int, int>();
        foreach (var row in ReadRows("MP_tousou.lst"))
            if (row.Length >= 2 && CampusRoomId.TryRead(row[0], out int source) && CampusRoomId.TryRead(row[1], out int destination))
                rooms[source] = destination;

        return rooms;
    }

    private static IEnumerable<CampusRoomRouteRow> ReadRoomRoutes(string file)
    {
        foreach (var row in ReadRows(file))
        {
            if (!CampusRoomId.TryRead(row[0], out int destination))
                continue;

            var steps = new List<int>();
            foreach (string cell in row.Skip(1))
            {
                if (cell.Length == 0)
                    continue;

                if (!CampusRoomId.TryRead(cell, out int step))
                {
                    steps.Clear();
                    break;
                }

                steps.Add(step);
            }

            if (steps.Count >= 2)
                yield return new(destination, steps.ToArray());
        }
    }

    private static bool ReadNumbers(string[] row, int firstColumn, Span<float> values)
    {
        if (row.Length < firstColumn + values.Length)
            return false;

        for (int valueIndex = 0; valueIndex < values.Length; valueIndex++)
        {
            if (!float.TryParse(
                row[firstColumn + valueIndex],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out values[valueIndex]) ||
                !float.IsFinite(values[valueIndex]))
            {
                return false;
            }
        }

        return true;
    }

    internal CampusRoomNavigation? Navigation(int roomId)
    {
        if (_navigation.TryGetValue(roomId, out var navigation))
        {
            return navigation;
        }

        if (Rooms.TryGetValue(roomId, out var room))
        {
            try
            {
                navigation = ReadNavigation(room);
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
            {
                string navigationLoadFailureMessage = $"Could not read AA2 room {roomId} navigation. {error.Message}";
                GD.PushWarning(navigationLoadFailureMessage);
            }
        }
        _navigation.Add(roomId, navigation);

        return navigation;
    }

    internal static CampusRoomNavigation? ReadNavigation(Room room)
    {
        if (room.Navigation.Length == 0 || Assets.Instance.ReadMember(Artwork, room.Navigation) is not { } navigationBytes)
            return null;

        var navigationModel = Assets.Instance.ReadModel(navigationBytes);

        return new(ReadNavigationLayout(navigationModel, room.AnchorGroups, ReadRows(room.LocalRoutes).ToArray()));
    }

    private const int TriangleVertexCount = 3;
    private const string RouteTerminator = "-9999";
    private readonly record struct CampusRoomFrame(XxFrame Frame, Transform3D Pose);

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
        foreach (var frame in Frames(model.Root, Transform3D.Identity))
            if (poses.TryAdd(frame.Frame.Name, frame.Pose) && frames.ContainsKey(frame.Frame.Name))
                frames[frame.Frame.Name] = frame;

        var floor = Triangles(frames.GetValueOrDefault("jimen").Frame).ToArray();
        var forbidden = Triangles(frames.GetValueOrDefault("NO_jimen").Frame).ToArray();
        var walls = Triangles(frames.GetValueOrDefault("kabe").Frame).ToArray();
        // The native LO indices enumerate URO children first, then END children.
        var wander = ReadAnchors(frames.GetValueOrDefault(groups.Wander)).ToArray();
        var exits = ReadAnchors(frames.GetValueOrDefault(groups.Exit)).ToArray();

        return new(poses, floor, forbidden, walls)
        {
            Wander = wander,
            Exits = exits,
            Seats = ReadAnchors(frames.GetValueOrDefault(groups.Seats)).ToArray(),
            Routes = ReadRoutes(rows, wander.Length + exits.Length)
        };
    }

    private static IEnumerable<CampusRoomTriangle> Triangles(XxFrame? frame)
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
            yield return new CampusRoomTriangle(firstVertexPosition, secondVertexPosition, thirdVertexPosition);
        }
    }

    private static IEnumerable<CampusRoomAnchor> ReadAnchors(CampusRoomFrame group)
    {
        return group.Frame is null ? [] : group.Frame.Children.Select(
            frame =>
            {
                string name = frame.Name;
                var pose = group.Pose * frame.Transform;

                return new CampusRoomAnchor(name, pose);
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
