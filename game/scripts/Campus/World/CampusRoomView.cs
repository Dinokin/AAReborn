using System.Globalization;
using System.Text;
using Godot;

public partial class CampusRoomView : Control
{
    private const string Tables = "jg2p00_00_00";
    private const string Artwork = "jg2p08_00_00";
    private const int PublicRoomCount = 40;
    private const int KaraokeRoom = 40;
    private const string StatueFrame = "MP_jizou_00";
    private const string ClothesHotspotType = "2";
    private static readonly Vector2I FrameSize = new(1280, 720);
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    private sealed record Backdrop(string File, Rect2 Bounds, int Mode);
    private sealed record Door(
        int Destination,
        Rect2 Bounds,
        string[] Anchors,
        Vector2? HintPosition,
        bool RequiresFollower = false);
    private sealed record Statue(Rect2 Bounds, Vector2 HintPosition);
    private sealed record Clothes(
        Rect2 Bounds,
        string Anchor,
        Vector2 HintPosition,
        int Gender);
    private sealed record Room(
        Backdrop[] Backdrops,
        string Model,
        string Navigation,
        string WanderGroup,
        string ExitGroup,
        string RouteTable,
        string LocalRoutes,
        float[] Camera,
        Door[] Doors,
        int[] Exits,
        Statue? Statue,
        Clothes? Clothes);

    private Dictionary<int, Room>? _rooms;
    private readonly Dictionary<int, Dictionary<int, int[]>> _routes = [];
    private readonly Dictionary<int, CampusRoomNavigation?> _navigation = [];
    private Dictionary<int, int>? _dismissalRooms;
    private Control? _layers;
    private Camera3D? _camera;
    private Node3D? _geometry;
    private Door? _clickedDoor;
    private int _room = -1;
    private TextureButton? _clothesButton;

    internal Node3D? ActorRoot
    {
        get; private set;
    }
    internal Transform3D SpawnTransform
    {
        get;
        private set;
    } = Transform3D.Identity;
    internal IReadOnlyList<Vector3> ArrivalPath
    {
        get;
        private set;
    } = [];
    internal event Action<int>? DoorSelected;
    internal event Action<int>? SpecialDoorSelected;
    internal Func<bool>? HasFollower
    {
        get; set;
    }
    internal event Action<Vector2>? FloorSelected;
    internal event Action? StatueSelected;
    internal event Action? ClothesSelected;
    internal Func<bool>? CanChangeClothes
    {
        get; set;
    }
    internal Func<Vector2, bool>? ClassmatePressed
    {
        get; set;
    }

    internal IReadOnlyList<Vector3> PathToStatue(Vector3 start, out Transform3D pose)
    {
        pose = Transform3D.Identity;
        if (!Rooms.TryGetValue(_room, out var room) || room.Statue is null ||
            Navigation(_room) is not { } navigation || !navigation.TryAnchor(StatueFrame, out pose))
        {
            return [];
        }

        return navigation.PathTo(start, pose.Origin);
    }

    internal IReadOnlyList<Vector3> PathToClothes(Vector3 start, out Transform3D pose)
    {
        pose = Transform3D.Identity;
        if (!Rooms.TryGetValue(_room, out var room) || room.Clothes is not { } clothes ||
            Navigation(_room) is not { } navigation || !navigation.TryAnchor(clothes.Anchor, out pose))
        {
            return [];
        }

        return navigation.PathTo(start, pose.Origin);
    }

    internal void RefreshClothesControl()
    {
        if (_clothesButton is not null)
        {
            _clothesButton.Disabled = CanChangeClothes?.Invoke() != true;
        }
    }

    internal bool CanShowRoom(int id)
    {
        return Rooms.ContainsKey(id);
    }

    internal IReadOnlyList<int> GetExits(int roomId)
    {
        return Rooms.TryGetValue(roomId, out var room) ? room.Exits : [];
    }

    internal int DismissalRoom(int room)
    {
        // 4EAD00 builds the room-indexed GetOut vector used by 5A85D0.
        if (_dismissalRooms is null)
        {
            _dismissalRooms = [];
            foreach (var row in ReadRows("MP_tousou.lst"))
            {
                if (row.Length >= 2 && ReadId(row[0], out int source) && ReadId(row[1], out int destination))
                {
                    _dismissalRooms[source] = destination;
                }
            }
        }

        return _dismissalRooms.GetValueOrDefault(room, -1);
    }

    internal IReadOnlyList<int> GetRoute(int origin, int destination)
    {
        if (!Rooms.TryGetValue(origin, out var room) || !CanShowRoom(destination))
        {
            return [];
        }

        if (origin == destination)
        {
            return [origin];
        }

        if (!_routes.TryGetValue(origin, out var routes))
        {
            routes = ReadRoutes(origin, room.RouteTable);
            _routes.Add(origin, routes);
        }

        return routes.TryGetValue(destination, out var path) ? path : [];
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mouse)
        {
            return;
        }

        if (ClassmatePressed?.Invoke(mouse.Position) != true)
        {
            FloorSelected?.Invoke(mouse.Position);
        }

        AcceptEvent();
    }

    internal IReadOnlyList<Vector3> PathToFloor(Vector3 start, Vector2 position)
    {
        if (Navigation(_room) is not { } navigation || !TryPointerRay(position, out var origin, out var ray))
        {
            return [];
        }

        return navigation.FloorAt(origin, ray) is { } point ? navigation.PathTo(start, point) : [];
    }

    internal bool TryPointerRay(Vector2 position, out Vector3 origin, out Vector3 ray)
    {
        origin = ray = Vector3.Zero;
        if (_camera is null || Size.X <= 0 || Size.Y <= 0)
        {
            return false;
        }

        var normalized = position / Size * 2 - Vector2.One;
        float tangent = Mathf.Tan(Mathf.DegToRad(_camera.Fov) * 0.5f);
        var direction = new Vector3(normalized.X * tangent * FrameSize.X / FrameSize.Y, -normalized.Y * tangent, -1);
        origin = _camera.Transform.Origin;
        ray = (_camera.Transform.Basis * direction).Normalized();

        return true;
    }

    internal bool TryFloorHeight(Vector3 position, out float height)
    {
        return TryFloorHeight(_room, position, out height);
    }

    internal bool TryFloorHeight(int room, Vector3 position, out float height)
    {
        height = position.Y;

        return Navigation(room) is { } navigation && navigation.TryFloorHeight(position, out height);
    }

    internal IReadOnlyList<Transform3D> ClassmateSpawns(int roomId)
    {
        if (!Rooms.TryGetValue(roomId, out var room) || Navigation(roomId) is not { } navigation)
        {
            return [];
        }

        var camera = MakeCamera(room.Camera);
        try
        {
            return navigation.WalkableWanderPoints()
                .OrderBy(
                    point => FrameDistance(camera, point.Origin))
                .Select(Upright)
                .ToArray();
        }
        finally
        {
            camera.Free();
        }
    }

    internal IReadOnlyList<Vector3> PathToClassmate(Vector3 start, Vector3 destination)
    {
        return PathInRoom(_room, start, destination);
    }

    internal IReadOnlyList<Vector3> PathInRoom(int room, Vector3 start, Vector3 destination)
    {
        return Navigation(room)?.PathTo(start, destination) ?? [];
    }

    internal IReadOnlyList<Vector3> PathIntoView(Vector3 start)
    {
        if (_camera is not { } camera || IsInView(start) || Navigation(_room) is not { } navigation)
        {
            return [];
        }
        // Some reciprocal doors enter from beyond the fixed camera. Continue to a native URO anchor.
        var candidates = navigation.WanderPoints.Select(
            point => point.Origin)
            .Where(IsInView)
            .OrderBy(start.DistanceSquaredTo);
        foreach (var candidate in candidates)
        {
            var path = navigation.PathTo(start, candidate);
            if (path.Count > 0)
            {
                return path;
            }
        }

        return [];

        bool IsInView(Vector3 position)
        {
            var screen = Project(camera, position);

            return screen.X is >= 0.10f and <= 0.90f && screen.Y is >= 0.20f and <= 0.88f;
        }
    }

    internal IReadOnlyList<Vector3> PathToDoor(Vector3 start, int destination, out string? exitFrame)
    {
        return PathToDoor(
            _room,
            start,
            destination,
            out exitFrame,
            _clickedDoor);
    }

    internal IReadOnlyList<Vector3> PathToDoor(
        int origin,
        Vector3 start,
        int destination,
        out string? exitFrame)
    {
        return PathToDoor(
            origin,
            start,
            destination,
            out exitFrame,
            null);
    }

    internal IReadOnlyList<Vector3> PathToSpecialDoor(Vector3 start, int destination)
    {
        return PathToDoor(
            _room,
            start,
            destination,
            out _,
            _clickedDoor,
            special: true);
    }

    internal IReadOnlyList<Vector3> PathToStationExit(Vector3 start, int destination, int variant)
    {
        // 4E13B0 selects the appropriate TO anchor in MP39 for the activity's destination.
        if (Navigation(39) is not { } navigation ||
            !TryStationAnchor(destination, variant, out var anchor))
        {
            return [];
        }

        var interior = navigation.DoorInterior(anchor);
        var path = navigation.PathTo(start, interior ?? anchor.Origin);

        return path.Count > 0 && interior.HasValue ? [.. path, anchor.Origin] : path;
    }

    internal bool TryStationAnchor(int destination, int variant, out Transform3D anchor)
    {
        anchor = default;

        return Navigation(39)?.TryAnchor($"MP39_TO_MP{destination:00}_{variant:00}", out anchor) == true;
    }

    internal bool TryKaraokeSeat(int seat, out Transform3D pose)
    {
        pose = default;

        return Navigation(KaraokeRoom)?.TryAnchor($"MP40_isu_GC_{seat:00}", out pose) == true;
    }

    private IReadOnlyList<Vector3> PathToDoor(
        int origin,
        Vector3 start,
        int destination,
        out string? exitFrame,
        Door? selected,
        bool special = false)
    {
        exitFrame = null;
        if (!Rooms.TryGetValue(origin, out var room) || Navigation(origin) is not { } navigation)
        {
            return [];
        }

        IEnumerable<Door> doors = selected is { } clicked && clicked.Destination == destination && clicked.RequiresFollower == special
            ? [clicked] : room.Doors.Where(
                door => door.Destination == destination && door.RequiresFollower == special);
        float distance = float.PositiveInfinity;
        IReadOnlyList<Vector3> shortest = [];
        foreach (string name in doors.SelectMany(
            door => door.Anchors).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!navigation.TryAnchor(name, out var anchor) || !special && Reciprocal(origin, destination, name) is null)
            {
                continue;
            }

            var inside = navigation.DoorInterior(anchor);
            var path = navigation.PathTo(start, inside ?? anchor.Origin);
            if (path.Count == 0)
            {
                continue;
            }

            var previous = start;
            float length = 0;
            foreach (var point in path)
            {
                length += previous.DistanceTo(point);
                previous = point;
            }
            length += previous.DistanceTo(anchor.Origin);
            if (length >= distance)
            {
                continue;
            }

            distance = length;
            exitFrame = name;
            shortest = inside.HasValue ? [.. path, anchor.Origin] : path;
        }

        return shortest;
    }

    internal bool TryCrossing(
        int origin,
        int destination,
        string exitFrame,
        out Transform3D spawn,
        out Vector3? inward)
    {
        spawn = Transform3D.Identity;
        inward = null;
        if (Reciprocal(origin, destination, exitFrame) is not { } arrival)
        {
            return false;
        }

        spawn = Upright(arrival);
        inward = Navigation(destination)?.DoorInterior(arrival);

        return true;
    }

    internal bool ShowRoom(int id, bool evening = false, string? crossing = null)
    {
        if (!Rooms.TryGetValue(id, out var room))
        {
            return false;
        }

        var layers = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore
        };
        try
        {
            Texture2D? additive = null;
            foreach (var backdrop in room.Backdrops.Where(
                layer => layer.Mode != 3))
            {
                var texture = LoadBackdrop(backdrop.File, evening);
                if (texture is null)
                {
                    if (backdrop.Mode == 0)
                    {
                        layers.Free();

                        return false;
                    }
                    continue;
                }
                var image = AddBackdrop(layers, backdrop, texture);
                if (backdrop.Mode == 1)
                {
                    image.Material = new CanvasItemMaterial
                    {
                        BlendMode = CanvasItemMaterial.BlendModeEnum.Add
                    };
                    if (backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
                    {
                        additive = texture;
                    }
                }
            }

            var hint = new TextureRect
            {
                Name = "DoorHint",
                Visible = false,
                MouseFilter = MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            };
            layers.AddChild(hint);
            var viewport = AddViewport(layers);
            var camera = MakeCamera(room.Camera);
            viewport.AddChild(camera);
            Node3D? geometry = null;
            if (room.Model.Length > 0 && ReadVariant(room.Model, evening) is { } model)
            {
                geometry = new CampusRoomGeometry(XxModel.Read(model), additive).Build();
                viewport.AddChild(geometry);
            }

            var actorRoot = new Node3D
            {
                Name = "Actors"
            };
            viewport.AddChild(actorRoot);
            var navigation = Navigation(id);
            var arrival = crossing is null ? null : Reciprocal(_room, id, crossing);
            if (crossing is not null && arrival is null)
            {
                layers.Free();

                return false;
            }
            var spawn = arrival is { } anchor ? Upright(anchor)
                : id == _room ? SpawnTransform : FindSpawn(id, navigation, camera);
            foreach (var backdrop in room.Backdrops.Where(
                layer => layer.Mode == 3))
            {
                if (LoadBackdrop(backdrop.File, evening) is { } texture)
                {
                    AddBackdrop(layers, backdrop, texture);
                }
            }

            _specialDoorButtons.Clear();
            foreach (var door in room.Doors)
            {
                if (door.RequiresFollower || CanShowRoom(door.Destination))
                {
                    AddDoor(layers, door, hint);
                }
            }

            if (room.Statue is { } statue)
            {
                AddStatue(layers, statue, hint);
            }

            _clothesButton = null;
            if (room.Clothes is { } clothes)
            {
                AddClothes(layers, clothes, hint);
            }

            _layers?.Hide();
            _layers?.QueueFree();
            AddChild(layers);
            layers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _layers = layers;
            _camera = camera;
            _geometry = geometry;
            _room = id;
            ActorRoot = actorRoot;
            SpawnTransform = spawn;
            ArrivalPath = arrival is { } entry && navigation?.DoorInterior(entry) is { } inward ? [inward] : [];

            return true;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            layers.Free();
            GD.PushWarning($"Could not load AA2 room {id}. {error.Message}");

            return false;
        }
    }

    private Dictionary<int, Room> Rooms
    {
        get
        {
            return _rooms ??= ReadRooms();
        }
    }

    private static Dictionary<int, Room> ReadRooms()
    {
        var rooms = new Dictionary<int, Room>();
        var cameras = ReadRows("cam.lst");
        foreach (var registration in ReadRows("js_map_00_00_00.lst"))
        {
            if (registration.Length < 5 || !int.TryParse(registration[0], out int id) ||
                id is < 0 or > KaraokeRoom || id >= cameras.Length)
            {
                continue;
            }

            var rows = ReadRows(registration[2]);
            int end2D = Array.FindIndex(
                rows,
                row => row[0] == "END_2D");
            int end3D = Array.FindIndex(
                rows,
                row => row[0] == "END_3D");
            if (end2D < 1 || end3D != end2D + 2 ||
                !ReadNumbers(
                    cameras[id],
                    0,
                    7,
                    out var camera) || camera[0] is <= 0 or >= Mathf.Pi)
            {
                continue;
            }

            var backdrops = new List<Backdrop>();
            foreach (var row in rows[..end2D])
            {
                if (!ReadNumbers(
                    row,
                    1,
                    5,
                    out var values) || values[0] <= 0 || values[1] <= 0 ||
                    values[4] is not (0 or 1 or 3))
                {
                    continue;
                }

                backdrops.Add(new Backdrop(row[0], new Rect2(
                    values[2],
                    values[3],
                    values[0],
                    values[1]), (int)values[4]));
            }
            if (!backdrops.Any(
                backdrop => backdrop.Mode == 0))
            {
                continue;
            }

            var carriers = rows[end2D + 1];
            var doors = new List<Door>();
            Statue? statue = null;
            Clothes? clothes = null;
            foreach (var row in ReadRows(registration[1] + "_2D.lst"))
            {
                if (row.Length < 8 || !ReadNumbers(
                    row,
                    1,
                    4,
                    out var bounds) ||
                    bounds[2] <= bounds[0] || bounds[3] <= bounds[1])
                {
                    continue;
                }

                var area = new Rect2(
                    bounds[0],
                    bounds[1],
                    bounds[2] - bounds[0],
                    bounds[3] - bounds[1]);
                Vector2? hint = ReadNumbers(
                    row,
                    8,
                    2,
                    out var label) ? new Vector2(label[0], label[1]) : null;
                if (row[0] == "0" && ReadId(row[7], out int destination))
                {
                    doors.Add(
                        new Door(
                            destination,
                            area,
                            row[5..7].Where(
                                name => name.Length > 0 && name != "-1").ToArray(),
                            hint));
                }
                else if (row[0] == "5" && int.TryParse(row[7], out destination) && destination is >= 45 and <= 52)
                {
                    doors.Add(
                        new Door(
                            destination,
                            area,
                            row[5..7].Where(
                                name => name.Length > 0 && name != "-1").ToArray(),
                            hint,
                            RequiresFollower: true));
                }
                else if (row[0] == "1" && row[5].Equals(StatueFrame, StringComparison.OrdinalIgnoreCase) && hint is { } position)
                {
                    statue = new Statue(area, position);
                }
                else if (row[0] == ClothesHotspotType && hint is { } clothesPosition &&
                    int.TryParse(row[7], out int gender))
                {
                    clothes = new Clothes(
                        area,
                        row[5],
                        clothesPosition,
                        gender);
                }
            }
            string model = MemberName(carriers, 0);
            string navigation = MemberName(carriers, 1);
            string wanderGroup = "";
            if (id == KaraokeRoom)
            {
                wanderGroup = "MP40_isu_GP_00";
            }
            else if (end3D + 2 < rows.Length)
            {
                wanderGroup = rows[end3D + 2][0];
            }

            string exitGroup = "";
            if (end3D + 1 < rows.Length)
            {
                exitGroup = rows[end3D + 1][0];
            }

            int[] exits = doors
                .Where(
                    door => !door.RequiresFollower)
                .Select(
                    door => door.Destination)
                .Distinct()
                .ToArray();
            var room = new Room(
                backdrops.ToArray(),
                model,
                navigation,
                wanderGroup,
                exitGroup,
                registration[3],
                registration[4],
                camera,
                doors.ToArray(),
                exits,
                statue,
                clothes);
            rooms.TryAdd(id, room);
        }

        return rooms;
    }

    private Dictionary<int, int[]> ReadRoutes(int origin, string file)
    {
        var routes = new Dictionary<int, int[]>();
        foreach (var row in ReadRows(file))
        {
            if (!ReadId(row[0], out int destination))
            {
                continue;
            }

            var steps = row.Skip(1)
                .Where(
                    step => step.Length > 0)
                .ToArray();
            var path = new int[steps.Length];
            if (path.Length < 2)
            {
                continue;
            }

            bool valid = true;
            for (int index = 0; index < steps.Length; index++)
            {
                if (ReadId(steps[index], out path[index]) && CanShowRoom(path[index]) &&
                    (index == 0 || GetExits(path[index - 1]).Contains(path[index])))
                {
                    continue;
                }

                valid = false;
                break;
            }
            if (valid && path[0] == origin && path[^1] == destination)
            {
                routes.TryAdd(destination, path);
            }
        }

        return routes;
    }

    private static bool ReadId(string text, out int id)
    {
        return int.TryParse(
            text,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out id) && id is >= 0 and < PublicRoomCount;
    }

    private static string MemberName(string[] row, int index)
    {
        return index < row.Length && row[index] != "-1" ? row[index] : "";
    }

    private static string[][] ReadRows(string file)
    {
        var bytes = Assets.Instance.ReadMember(Tables, file);

        return bytes is null ? [] : ShiftJis.GetString(bytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(
                line => line.TrimEnd('\r').Split('\t'))
            .ToArray();
    }

    private static bool ReadNumbers(
        string[] row,
        int offset,
        int count,
        out float[] values)
    {
        values = new float[count];
        if (row.Length < offset + count)
        {
            return false;
        }

        for (int index = 0; index < count; index++)
        {
            if (!float.TryParse(
                row[offset + index],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out values[index]) ||
                !float.IsFinite(values[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static byte[]? ReadVariant(string file, bool evening)
    {
        return (evening ? Assets.Instance.ReadMember(Artwork, "U_" + file) : null) ?? Assets.Instance.ReadMember(Artwork, file);
    }

    private static Texture2D? LoadBackdrop(string file, bool evening)
    {
        return (evening ? Assets.Instance.Texture(Artwork, "U_" + file) : null) ?? Assets.Instance.Texture(Artwork, file);
    }

    internal Control CreateEncounterBackdrop(
        int id,
        bool evening,
        int initiator,
        int recipient)
    {
        var layers = new Control
        {
            Name = "CampusBackdrop",
            MouseFilter = MouseFilterEnum.Ignore
        };
        if (!Rooms.TryGetValue(id, out var room))
        {
            AddPrivateBackdrop(layers, id, evening);

            return layers;
        }
        foreach (var backdrop in room.Backdrops.Where(
            layer => layer.Mode != 3))
        {
            if (LoadBackdrop(backdrop.File, evening) is not { } texture)
            {
                continue;
            }

            var image = AddBackdrop(layers, backdrop, texture);
            if (backdrop.Mode == 1)
            {
                image.Material = new CanvasItemMaterial
                {
                    BlendMode = CanvasItemMaterial.BlendModeEnum.Add
                };
            }
        }
        // 4F1850 retains the live ordinary-room pass behind the scene. Sharing
        // its viewport texture keeps moving background actors live; duplicating
        // their current meshes here freezes both movement and animation.
        if (id == _room && _layers?.GetNodeOrNull<TextureRect>("RoomGeometry") is { Texture: { } liveRoom })
        {
            var background = new TextureRect
            {
                Name = "LiveRoomGeometry",
                Texture = liveRoom,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            layers.AddChild(background);
            background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }
        foreach (var backdrop in room.Backdrops.Where(
            layer => layer.Mode == 3))
        {
            if (LoadBackdrop(backdrop.File, evening) is { } texture)
            {
                AddBackdrop(layers, backdrop, texture);
            }
        }

        return layers;
    }

    private static TextureRect AddBackdrop(Control parent, Backdrop backdrop, Texture2D texture)
    {
        var image = new TextureRect
        {
            Name = Path.GetFileNameWithoutExtension(backdrop.File),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = texture,
            Position = backdrop.Bounds.Position,
            Size = backdrop.Bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        parent.AddChild(image);

        return image;
    }

    private static SubViewport AddViewport(Control parent)
    {
        var output = new TextureRect
        {
            Name = "RoomGeometry",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        parent.AddChild(output);
        output.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var viewport = new SubViewport
        {
            Size = FrameSize,
            OwnWorld3D = true,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible,
        };
        output.AddChild(viewport);
        ViewportResolution.FitWindow(viewport, FrameSize);
        output.Texture = viewport.GetTexture();

        return viewport;
    }

    private static Camera3D MakeCamera(float[] values)
    {
        var x = new Basis(Vector3.Right, Mathf.DegToRad(values[4]));
        var y = new Basis(Vector3.Up, Mathf.DegToRad(values[5]));
        var z = new Basis(Vector3.Back, Mathf.DegToRad(values[6]));

        return new Camera3D
        {
            Name = "RoomCamera",
            Current = true,
            Near = 0.5f,
            Far = 10000,
            Fov = Mathf.RadToDeg(values[0]),
            KeepAspect = Camera3D.KeepAspectEnum.Height,
            Transform = new Transform3D(z * y * x, new Vector3(values[1], values[2], values[3])),
        };
    }

    private CampusRoomNavigation? Navigation(int id)
    {
        if (_navigation.TryGetValue(id, out var navigation))
        {
            return navigation;
        }

        if (Rooms.TryGetValue(id, out var room) && room.Navigation.Length > 0)
        {
            try
            {
                if (Assets.Instance.ReadMember(Artwork, room.Navigation) is { } bytes)
                {
                    navigation = new CampusRoomNavigation(
                        XxModel.Read(bytes),
                        room.WanderGroup,
                        room.ExitGroup,
                        ReadRows(room.LocalRoutes));
                }
            }
            catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
            {
                GD.PushWarning($"Could not read AA2 room {id} navigation. {error.Message}");
            }
        }
        _navigation.Add(id, navigation);

        return navigation;
    }

    private Transform3D? Reciprocal(int origin, int destination, string exitFrame)
    {
        if (!Rooms.TryGetValue(destination, out var room) || Navigation(destination) is not { } navigation)
        {
            return null;
        }

        var ordinal = exitFrame.AsSpan(exitFrame.LastIndexOf('_') + 1);
        Transform3D? fallback = null;
        foreach (string name in room.Doors.Where(
            door => door.Destination == origin).SelectMany(
                door => door.Anchors))
        {
            if (!navigation.TryAnchor(name, out var pose))
            {
                continue;
            }

            if (name.AsSpan(name.LastIndexOf('_') + 1).Equals(ordinal, StringComparison.Ordinal))
            {
                return pose;
            }

            if (fallback is null && navigation.DoorInterior(pose).HasValue)
            {
                fallback = pose;
            }
        }

        return fallback;
    }

    private Transform3D FindSpawn(int id, CampusRoomNavigation? navigation, Camera3D camera)
    {
        if (navigation is null)
        {
            return Transform3D.Identity;
        }
        // This authored anchor is closest to the player's feet in the native morning station capture.
        if (id == 39 && _room < 0 && navigation.TryAnchor("MP39_URO_GC_07", out var arrival))
        {
            return Upright(arrival);
        }

        return Upright(
            navigation.WanderPoints.OrderBy(
                pose => FrameDistance(camera, pose.Origin))
            .FirstOrDefault(Transform3D.Identity));
    }

    private static Transform3D Upright(Transform3D pose)
    {
        return new(new Basis(Vector3.Up, Mathf.Atan2(pose.Basis.Z.X, pose.Basis.Z.Z)), pose.Origin);
    }

    private static float FrameDistance(Camera3D camera, Vector3 world)
    {
        return Project(camera, world).DistanceSquaredTo(new Vector2(0.52f, 0.73f));
    }

    private static Vector2 Project(Camera3D camera, Vector3 world)
    {
        var local = camera.Transform.AffineInverse() * world;
        if (local.Z >= -camera.Near)
        {
            return new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        }

        float halfHeight = -local.Z * Mathf.Tan(Mathf.DegToRad(camera.Fov) * 0.5f);
        float halfWidth = halfHeight * FrameSize.X / FrameSize.Y;

        return new Vector2(0.5f + local.X / (2 * halfWidth), 0.5f - local.Y / (2 * halfHeight));
    }

    private void AddDoor(Control parent, Door door, TextureRect hint)
    {
        var button = new TextureButton
        {
            Name = $"Door{door.Destination}",
            Position = door.Bounds.Position,
            Size = door.Bounds.Size,
            IgnoreTextureSize = true,
            FocusMode = FocusModeEnum.None,
        };
        button.Pressed += () =>
        {
            if (door.RequiresFollower && HasFollower?.Invoke() != true)
            {
                return;
            }

            if (ClassmatePressed?.Invoke(GetLocalMousePosition()) == true)
            {
                return;
            }

            _clickedDoor = door;
            try
            {
                if (door.RequiresFollower)
                {
                    SpecialDoorSelected?.Invoke(door.Destination);
                }
                else
                {
                    DoorSelected?.Invoke(door.Destination);
                }
            }
            finally { _clickedDoor = null; }
        };
        button.MouseEntered += () =>
        {
            if (door.HintPosition is not { } position || door.RequiresFollower && HasFollower?.Invoke() != true)
            {
                return;
            }

            hint.Texture = Assets.Instance.Texture(FormattableString.Invariant($"mpsp_00_00_{door.Destination:D2}.tga"));
            hint.Position = position;
            if (hint.Texture is { } texture)
            {
                hint.Size = texture.GetSize() * 0.5f;
            }

            hint.Visible = hint.Texture is not null;
        };
        button.MouseExited += hint.Hide;
        if (door.RequiresFollower)
        {
            _specialDoorButtons.Add((button, hint));
            RefreshSpecialDoors();
        }
        parent.AddChild(button);
    }

    private void AddStatue(Control parent, Statue statue, TextureRect hint)
    {
        var button = new TextureButton
        {
            Name = "BuddhistStatue",
            AccessibilityName = "Buddhist statue",
            Position = statue.Bounds.Position,
            Size = statue.Bounds.Size,
            IgnoreTextureSize = true,
            FocusMode = FocusModeEnum.None,
        };
        button.Pressed += () =>
        {
            if (ClassmatePressed?.Invoke(GetLocalMousePosition()) != true)
            {
                StatueSelected?.Invoke();
            }
        };
        button.MouseEntered += () =>
        {
            hint.Texture = Assets.Instance.Texture("mpsp_01_00_00.tga");
            hint.Position = statue.HintPosition;
            if (hint.Texture is { } texture)
            {
                hint.Size = texture.GetSize() * 0.5f;
            }

            hint.Visible = hint.Texture is not null;
        };
        button.MouseExited += hint.Hide;
        parent.AddChild(button);
    }

    private void AddClothes(Control parent, Clothes clothes, TextureRect hint)
    {
        var button = new TextureButton
        {
            Name = "ChangeClothes",
            AccessibilityName = "Change clothes",
            Position = clothes.Bounds.Position,
            Size = clothes.Bounds.Size,
            IgnoreTextureSize = true,
            FocusMode = FocusModeEnum.None,
        };

        void OnPressed()
        {
            if (CanChangeClothes?.Invoke() != true)
            {
                return;
            }

            Vector2 mousePosition = GetLocalMousePosition();
            if (ClassmatePressed?.Invoke(mousePosition) == true)
            {
                return;
            }

            ClothesSelected?.Invoke();
        }

        void OnMouseEntered()
        {
            if (CanChangeClothes?.Invoke() != true)
            {
                return;
            }

            //561480 uses the changing-room action hint, separate from room labels.
            FormattableString hintName = $"mpsp_02_00_{clothes.Gender:00}.tga";
            string file = FormattableString.Invariant(hintName);
            hint.Texture = Assets.Instance.Texture(file);
            hint.Position = clothes.HintPosition;
            if (hint.Texture is { } texture)
            {
                hint.Size = texture.GetSize() * 0.5f;
            }
            hint.Visible = hint.Texture is not null;
        }

        button.Pressed += OnPressed;
        button.MouseEntered += OnMouseEntered;
        button.MouseExited += hint.Hide;
        parent.AddChild(button);
        _clothesButton = button;
        RefreshClothesControl();
    }
}
