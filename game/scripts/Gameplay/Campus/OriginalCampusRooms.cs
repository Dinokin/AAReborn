using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal static class OriginalCampusRooms
{
    private const int FirstPrivateBackdropRoom = 45;
    private const int LastPrivateBackdropRoom = 52;
    private const int CameraValueCount = 7;
    private const int BackdropValueCount = 5;
    private const int HotspotMinimumColumns = 8;
    private const int HotspotBoundsCount = 4;
    private const int HotspotHintColumn = 8;
    private const int HotspotHintValueCount = 2;
    private const int RoomRegistrationColumns = 5;
    private const int SeatGroupRowOffset = 3;
    private const string StatueFrame = "MP_jizou_00";

    internal static readonly Vector2I FrameSize = new(1280, 720);

    internal static Dictionary<int, Room> ReadRooms()
    {
        var rooms = new Dictionary<int, Room>();
        string[][] cameras = ReadRows("cam.lst").ToArray();
        Span<float> camera = stackalloc float[CameraValueCount];
        Span<float> bounds = stackalloc float[HotspotBoundsCount];
        Span<float> label = stackalloc float[HotspotHintValueCount];

        foreach (string[] registration in ReadRows("js_map_00_00_00.lst"))
        {
            if (registration.Length < RoomRegistrationColumns || !int.TryParse(registration[0], out int roomId) || roomId is < 0 or > (int)CampusRoom.Karaoke || roomId >= cameras.Length)
                continue;

            string[][] rows = ReadRows(registration[2]).ToArray();
            int end2DRowIndex = -1;
            int end3DRowIndex = -1;

            for (var row = 0; row < rows.Length; row++)
            {
                if (end2DRowIndex < 0 && rows[row][0] == "END_2D")
                    end2DRowIndex = row;
                else if (end3DRowIndex < 0 && rows[row][0] == "END_3D")
                    end3DRowIndex = row;

                if (end2DRowIndex >= 0 && end3DRowIndex >= 0)
                    break;
            }

            if (end2DRowIndex < 1 || end3DRowIndex != end2DRowIndex + 2 || !ReadNumbers(cameras[roomId], 0, camera) || camera[0] is <= 0 or >= Mathf.Pi)
                continue;

            var backdrops = new List<Backdrop>();
            var hasBase = false;

            for (var row = 0; row < end2DRowIndex; row++)
            {
                if (ReadBackdrop(rows[row]) is not { } backdrop)
                    continue;

                backdrops.Add(backdrop);
                hasBase |= backdrop.Mode == BackdropMode.Base;
            }

            if (!hasBase)
                continue;

            string[] carriers = rows[end2DRowIndex + 1];
            var doors = new List<Door>();
            Hotspot? statue = null;
            Clothes? clothes = null;
            Hotspot? clubChange = null;
            string hotspotTableFile = registration[1] + "_2D.lst";

            foreach (string[] hotspotRow in ReadRows(hotspotTableFile))
            {
                if (hotspotRow.Length < HotspotMinimumColumns || !ReadNumbers(hotspotRow, 1, bounds) || bounds[2] <= bounds[0] || bounds[3] <= bounds[1])
                    continue;

                float hotspotX = bounds[0];
                float hotspotY = bounds[1];
                float hotspotWidth = bounds[2] - bounds[0];
                float hotspotHeight = bounds[3] - bounds[1];
                var area = new Rect2(hotspotX, hotspotY, hotspotWidth, hotspotHeight);
                Vector2? hint = ReadNumbers(hotspotRow, HotspotHintColumn, label) ? new Vector2(label[0], label[1]) : null;

                HotspotKind? kind = hotspotRow[0] switch
                {
                    "0" => HotspotKind.Door,
                    "1" => HotspotKind.Statue,
                    "2" => HotspotKind.Clothes,
                    "5" => HotspotKind.SpecialDoor,
                    "6" => HotspotKind.ClubChange,
                    _ => null
                };

                switch (kind)
                {
                    case HotspotKind.Door when CampusRoomId.TryRead(hotspotRow[7], out int destination):
                        AddDoorRow(destination, false);

                        break;
                    case HotspotKind.SpecialDoor when int.TryParse(hotspotRow[7], out int privateDestination) && privateDestination is >= FirstPrivateBackdropRoom and <= LastPrivateBackdropRoom:
                        AddDoorRow(privateDestination, true);

                        break;
                    case HotspotKind.Statue when hotspotRow[5].Equals(StatueFrame, StringComparison.OrdinalIgnoreCase) && hint is { } position:
                        statue = new Hotspot(area, position, StatueFrame);

                        break;
                    case HotspotKind.Clothes when hint is { } clothesPosition && int.TryParse(hotspotRow[7], out int gender):
                        clothes = new Clothes(area, hotspotRow[5], clothesPosition, gender);

                        break;
                    case HotspotKind.ClubChange when hint is { } clubPosition:
                        clubChange = new Hotspot(area, clubPosition, hotspotRow[5]);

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
                    string[] anchors = hotspotRow[5..7].Where(name => name.Length > 0 && name != "-1").ToArray();
                    doors.Add(new Door(new CampusRoomDoor(destination, anchors, requiresFollower), area, hint));
                }
            }

            string model = MemberName(carriers, 0);
            string navigation = MemberName(carriers, 1);
            var wanderGroup = "";

            if (roomId == (int)CampusRoom.Karaoke)
                wanderGroup = "MP40_isu_GP_00";
            else if (end3DRowIndex + 2 < rows.Length)
                wanderGroup = rows[end3DRowIndex + 2][0];

            var exitGroup = "";

            if (end3DRowIndex + 1 < rows.Length)
                exitGroup = rows[end3DRowIndex + 1][0];

            string seatGroup = end3DRowIndex + SeatGroupRowOffset < rows.Length ? rows[end3DRowIndex + SeatGroupRowOffset][0] : "";
            int[] exits = doors.Where(door => !door.Route.RequiresFollower).Select(door => door.Route.Destination).Distinct().ToArray();

            var room = new Room(backdrops.ToArray(), model, navigation, new CampusRoomAnchorGroups(wanderGroup, exitGroup, seatGroup), registration[4], camera.ToArray(), doors.ToArray(), new CampusRoomRouteData(registration[3], exits, doors.Select(door => door.Route).ToArray()), statue, clothes)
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

        string[]? registration = ReadRows("js_map_00_00_00.lst").FirstOrDefault(MatchesRoom);

        if (registration is null)
            yield break;

        foreach (string[] row in ReadRows(registration[2]))
        {
            if (row[0] == "END_2D")
                yield break;

            if (ReadBackdrop(row) is { } backdrop)
                yield return backdrop;
        }

        bool MatchesRoom(string[] row) => row.Length >= 3 && int.TryParse(row[0], out int roomId) && roomId == destination;
    }

    private static Backdrop? ReadBackdrop(string[] row)
    {
        Span<float> values = stackalloc float[BackdropValueCount];

        if (!ReadNumbers(row, 1, values) || values[0] <= 0 || values[1] <= 0 || values[4] is not ((int)BackdropMode.Base or (int)BackdropMode.Additive or (int)BackdropMode.Foreground))
            return null;

        return new Backdrop(row[0], new Rect2(values[2], values[3], values[0], values[1]), (BackdropMode)(int)values[4]);
    }

    private static string MemberName(string[] row, int columnIndex) => columnIndex < row.Length && row[columnIndex] != "-1" ? row[columnIndex] : "";

    internal static IEnumerable<string[]> ReadRows(string file)
    {
        byte[]? bytes = Assets.Instance.ReadSharedMember(OriginalTableFiles.Play, file);

        return bytes is null ? [] : SplitRows(OriginalTableFormat.DecodeShiftJis(bytes));
    }

    private static IEnumerable<string[]> SplitRows(string table)
    {
        var start = 0;

        while (start < table.Length)
        {
            int newline = table.IndexOf('\n', start);
            int end = newline < 0 ? table.Length : newline;

            if (end != start)
                yield return table.AsSpan(start, end - start).TrimEnd('\r').ToString().Split('\t');

            start = end + 1;
        }
    }

    internal static Dictionary<int, int> ReadDismissalRooms()
    {
        // 4EAD00 builds the room-indexed GetOut vector used by 5A85D0.
        var rooms = new Dictionary<int, int>();

        foreach (string[] row in ReadRows("MP_tousou.lst"))
        {
            if (row.Length >= 2 && CampusRoomId.TryRead(row[0], out int source) && CampusRoomId.TryRead(row[1], out int destination))
                rooms[source] = destination;
        }

        return rooms;
    }

    internal static IEnumerable<CampusRoomRouteRow> ReadRoomRoutes(string file)
    {
        var steps = new List<int>();

        foreach (string[] row in ReadRows(file))
        {
            if (!CampusRoomId.TryRead(row[0], out int destination))
                continue;

            steps.Clear();

            for (var column = 1; column < row.Length; column++)
            {
                string cell = row[column];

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
                yield return new CampusRoomRouteRow(destination, steps.ToArray());
        }
    }

    private static bool ReadNumbers(string[] row, int firstColumn, Span<float> values)
    {
        if (row.Length < firstColumn + values.Length)
            return false;

        for (var valueIndex = 0; valueIndex < values.Length; valueIndex++)
        {
            if (!float.TryParse(row[firstColumn + valueIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out values[valueIndex]) || !float.IsFinite(values[valueIndex]))
                return false;
        }

        return true;
    }

    internal enum BackdropMode
    {
        Base = 0,
        Additive = 1,
        Foreground = 3
    }

    private enum HotspotKind
    {
        Door = 0,
        Statue = 1,
        Clothes = 2,
        SpecialDoor = 5,
        ClubChange = 6
    }

    internal sealed record Backdrop(string File, Rect2 Bounds, BackdropMode Mode);

    internal sealed record Door(CampusRoomDoor Route, Rect2 Bounds, Vector2? HintPosition);

    internal sealed record Hotspot(Rect2 Bounds, Vector2 HintPosition, string Anchor);

    internal sealed record Clothes(Rect2 Bounds, string Anchor, Vector2 HintPosition, int Gender);

    internal sealed record Room(Backdrop[] Backdrops, string Model, string Navigation, CampusRoomAnchorGroups AnchorGroups, string LocalRoutes, float[] Camera, Door[] Doors, CampusRoomRouteData Routes, Hotspot? Statue, Clothes? Clothes)
    {
        internal Hotspot? ClubChange { get; init; }
    }
}