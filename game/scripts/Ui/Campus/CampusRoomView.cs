using System.Globalization;
using System.Text;
using Godot;

internal readonly record struct CampusPointerRay(Vector3 Origin, Vector3 Direction);

internal readonly record struct CampusDoorCrossing(Transform3D Spawn, Vector3? Inward);

internal readonly record struct CampusAnchorPath(IReadOnlyList<Vector3> Points, Transform3D Pose);

internal readonly record struct CampusDoorPath(IReadOnlyList<Vector3> Points, string? ExitFrame);

public partial class CampusRoomView : Control
{
    private const string Tables = "jg2p00_00_00";
    private const string Artwork = "jg2p08_00_00";
    private const int MinimumDetourPoints = 2;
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
    private const float VisibleFrameLeft = 0.10f;
    private const float VisibleFrameRight = 0.90f;
    private const float VisibleFrameTop = 0.20f;
    private const float VisibleFrameBottom = 0.88f;
    private const float RoomCameraNear = 0.5f;
    private const float RoomCameraFar = 10000;
    private const float HintScale = 0.5f;
    private static readonly Vector2 SpawnFocus = new(0.52f, 0.73f);

    private enum BackdropMode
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
    private const string StatueFrame = "MP_jizou_00";
    private static readonly Vector2I FrameSize = new(1280, 720);
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    private sealed record Backdrop(string File, Rect2 Bounds, BackdropMode Mode);
    internal readonly record struct RoomArtKey(int RoomId, bool Evening);
    private sealed record LoadedBackdrop(Backdrop Definition, Texture2D Texture);
    private sealed record RoomArt(IReadOnlyList<LoadedBackdrop> Backdrops, Node3D? Geometry);
    internal sealed record PreparedRoomArt(RoomArtKey Key, IReadOnlyDictionary<string, Image?> Backdrops, XxModel? Model, CampusRoomNavigation? Navigation) : IDisposable
    {
        private Dictionary<int, Room>? _roomDefinitions;
        private Dictionary<int, CampusRoomNavigation>? _arrivalNavigation;

        internal static PreparedRoomArt? ReadInitial(int roomId, bool evening, IReadOnlyList<int> arrivalRooms)
        {
            var rooms = ReadRooms();
            if (!rooms.TryGetValue(roomId, out var room))
                return null;

            var prepared = ReadPreparedRoomArt(new(roomId, evening), room, [], readNavigation: true);
            if (prepared is null)
                return null;

            prepared._roomDefinitions = rooms;
            prepared._arrivalNavigation = [];
            foreach (int arrivalRoomId in arrivalRooms)
            {
                if (arrivalRoomId == roomId || !rooms.TryGetValue(arrivalRoomId, out var arrivalRoom))
                    continue;

                try
                {
                    if (ReadNavigation(arrivalRoom) is { } navigation)
                        prepared._arrivalNavigation.Add(arrivalRoomId, navigation);
                }
                catch (Exception error) when (IsRoomAssetError(error) || error is UnauthorizedAccessException)
                {
                    // A room still loads its navigation on demand if preparation fails.
                }
            }

            return prepared;
        }

        internal void ApplyInitialTables(CampusRoomView view)
        {
            view._rooms ??= _roomDefinitions;
            if (_arrivalNavigation is null)
                return;

            foreach (var (roomId, navigation) in _arrivalNavigation)
                view._navigation.TryAdd(roomId, navigation);
        }

        public void Dispose()
        {
            DisposeBackdropImages(Backdrops.Values);
        }
    }
    private sealed record Door(
        int Destination,
        Rect2 Bounds,
        string[] Anchors,
        Vector2? HintPosition,
        bool RequiresFollower = false);
    private sealed record Hotspot(Rect2 Bounds, Vector2 HintPosition, string Anchor);
    private sealed record Clothes(
        Rect2 Bounds,
        string Anchor,
        Vector2 HintPosition,
        int Gender);
    private sealed record Room(
        Backdrop[] Backdrops,
        string Model,
        string Navigation,
        CampusRoomAnchorGroups AnchorGroups,
        string RouteTable,
        string LocalRoutes,
        float[] Camera,
        Door[] Doors,
        int[] Exits,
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
    private readonly Dictionary<RoomArtKey, RoomArt> _roomArt = [];
    private readonly Dictionary<string, Texture2D?> _backdropTextures = new(StringComparer.OrdinalIgnoreCase);
    private Control? _layers;
    private Camera3D? _camera;
    private Door? _clickedDoor;
    private int _roomId = -1;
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
    internal event Action? ClubChangeSelected;
    internal Func<bool>? CanChangeClothes
    {
        get; set;
    }
    internal Func<bool>? CanChangeClub
    {
        get; set;
    }
    internal Func<Vector2, bool>? ClassmatePressed
    {
        get; set;
    }

    internal CampusAnchorPath PathToStatue(Vector3 start)
    {
        return PathToHotspot(start, Rooms.GetValueOrDefault(_roomId)?.Statue);
    }

    internal CampusAnchorPath PathToClubDesk(Vector3 start)
    {
        return PathToHotspot(start, Rooms.GetValueOrDefault(_roomId)?.ClubChange);
    }

    private CampusAnchorPath PathToHotspot(Vector3 start, Hotspot? hotspot)
    {
        var pose = Transform3D.Identity;
        if (hotspot is null || Navigation(_roomId) is not { } navigation || !navigation.TryAnchor(hotspot.Anchor, out pose))
            return new([], pose);

        return new(navigation.PathTo(start, pose.Origin, hotspot.Anchor), pose);
    }

    internal CampusAnchorPath PathToClothes(Vector3 start)
    {
        var pose = Transform3D.Identity;
        if (!Rooms.TryGetValue(_roomId, out var room) || room.Clothes is not { } clothes ||
            Navigation(_roomId) is not { } navigation || !navigation.TryAnchor(clothes.Anchor, out pose))
        {
            return new([], pose);
        }

        var points = navigation.PathTo(start, pose.Origin, clothes.Anchor);

        return new(points, pose);
    }

    internal void SetHotspotsVisible(bool visible)
    {
        if (_layers is null)
            return;

        foreach (var button in _layers.GetChildren().OfType<TextureButton>())
        {
            button.Visible = visible;
        }
        if (!visible)
        {
            _layers.GetNode<TextureRect>("DoorHint").Hide();
        }
    }

    internal void RefreshClothesControl()
    {
        if (_clothesButton is not null)
        {
            _clothesButton.Disabled = CanChangeClothes?.Invoke() != true;
        }
    }

    internal bool CanShowRoom(int roomId)
    {
        return Rooms.ContainsKey(roomId);
    }

    internal IReadOnlyList<int> GetExits(int roomId)
    {
        return Rooms.TryGetValue(roomId, out var room) ? room.Exits : [];
    }

    internal IEnumerable<int> RoomIds => Rooms.Keys;

    private CampusRoomRoutes Routes
    {
        get
        {
            return _routes ??= new(room => Rooms.GetValueOrDefault(room)?.RouteTable, GetExits, ReadRows);
        }
    }

    internal int DismissalRoom(int roomId)
    {
        return Routes.DismissalRoom(roomId);
    }

    internal IReadOnlyList<int> GetRoute(int origin, int destination)
    {
        return Routes.GetRoute(origin, destination);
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
        if (Navigation(_roomId) is not { } navigation || PointerRay(position) is not { } ray)
        {
            return [];
        }

        return navigation.FloorAt(ray.Origin, ray.Direction) is { } point ? navigation.PathTo(start, point) : [];
    }

    internal CampusPointerRay? PointerRay(Vector2 position)
    {
        if (_camera is null || Size.X <= 0 || Size.Y <= 0)
        {
            return null;
        }

        var normalized = position / Size * 2 - Vector2.One;
        float halfVerticalFovRadians = Mathf.DegToRad(_camera.Fov) * 0.5f;
        float tangent = Mathf.Tan(halfVerticalFovRadians);
        float cameraRayX = normalized.X * tangent * FrameSize.X / FrameSize.Y;
        float cameraRayY = -normalized.Y * tangent;
        var direction = new Vector3(cameraRayX, cameraRayY, -1);
        var origin = _camera.Transform.Origin;
        var ray = (_camera.Transform.Basis * direction).Normalized();

        return new(origin, ray);
    }

    internal bool TryFloorHeight(Vector3 position, out float height)
    {
        return TryFloorHeight(_roomId, position, out height);
    }

    internal bool TryFloorHeight(int roomId, Vector3 position, out float height)
    {
        height = position.Y;

        return Navigation(roomId) is { } navigation && navigation.TryFloorHeight(position, out height);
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
                .Select(
                    Upright)
                .ToArray();
        }
        finally
        {
            camera.Free();
        }
    }

    internal IReadOnlyList<Vector3> PathToClassmate(Vector3 start, Vector3 destination)
    {
        return PathToClassmate(_roomId, start, destination);
    }

    internal IReadOnlyList<Vector3> PathToClassmate(int roomId, Vector3 start, Vector3 destination)
    {
        // 554BC0/5559E0 route to the live model position, including poses along authored exits through NO_jimen.
        return Navigation(roomId)?.PathTo(start, destination, actorGoal: true) ?? [];
    }

    internal IReadOnlyList<Vector3> PathInRoom(int roomId, Vector3 start, Vector3 destination)
    {
        return Navigation(roomId)?.PathTo(start, destination) ?? [];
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

    internal IReadOnlyList<Vector3> PathIntoView(Vector3 start)
    {
        if (_camera is not { } camera || IsInView(start) || Navigation(_roomId) is not { } navigation)
        {
            return [];
        }
        // Some reciprocal doors enter from beyond the fixed camera. Continue to a native URO anchor.
        var candidates = navigation.WanderPoints.Select(
            point => point.Origin)
            .Where(
                IsInView)
            .OrderBy(
                start.DistanceSquaredTo);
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

            return screen.X is >= VisibleFrameLeft and <= VisibleFrameRight && screen.Y is >= VisibleFrameTop and <= VisibleFrameBottom;
        }
    }

    internal CampusDoorPath PathToDoor(Vector3 start, int destination)
    {
        return PathToDoor(
            _roomId,
            start,
            destination,
            _clickedDoor);
    }

    internal CampusDoorPath PathToDoor(int origin, Vector3 start, int destination)
    {
        return PathToDoor(
            origin,
            start,
            destination,
            null);
    }

    internal IReadOnlyList<Vector3> PathToSpecialDoor(Vector3 start, int destination)
    {
        return PathToDoor(
            _roomId,
            start,
            destination,
            _clickedDoor,
            special: true).Points;
    }

    internal IReadOnlyList<Vector3> PathToSpecialDoor(int origin, Vector3 start, int destination)
    {
        return PathToDoor(origin, start, destination, null, special: true).Points;
    }

    internal IReadOnlyList<Vector3> PathToStationExit(Vector3 start, int destination, int variant)
    {
        // 4E13B0 selects the appropriate TO anchor in MP39 for the activity's destination.
        if (Navigation((int)CampusRoom.Station) is not { } navigation ||
            !TryStationAnchor(destination, variant, out var anchor))
        {
            return [];
        }

        string anchorName = $"MP39_TO_MP{destination:00}_{variant:00}";

        return navigation.PathTo(start, anchor.Origin, anchorName);
    }

    internal bool TryStationAnchor(int destination, int variant, out Transform3D anchor)
    {
        var result = DoorExitAnchor((int)CampusRoom.Station, destination, variant);
        anchor = result.GetValueOrDefault();

        return result.HasValue;
    }

    internal Transform3D? DoorExitAnchor(int room, int destination, int variant)
    {
        string anchorName = $"MP{room:00}_TO_MP{destination:00}_{variant:00}";

        return Navigation(room) is { } navigation && navigation.TryAnchor(anchorName, out var anchor) ? anchor : null;
    }

    internal bool TryKaraokeSeat(int chairIndex, out Transform3D pose)
    {
        pose = default;

        if (Navigation((int)CampusRoom.Karaoke) is not { } navigation)

            return false;

        string anchorName = $"MP40_isu_GC_{chairIndex:00}";

        return navigation.TryAnchor(anchorName, out pose);
    }

    internal Transform3D? SeatPose(int roomId, int seat)
    {
        return Navigation(roomId)?.SeatPose(seat);
    }

    private CampusDoorPath PathToDoor(
        int origin,
        Vector3 start,
        int destination,
        Door? selected,
        bool special = false)
    {
        string? exitFrame = null;
        if (!Rooms.TryGetValue(origin, out var room) || Navigation(origin) is not { } navigation)
        {
            return new([], exitFrame);
        }

        IEnumerable<Door> doors = selected is { } clicked && clicked.Destination == destination && clicked.RequiresFollower == special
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

    internal Func<PreparedRoomArt?>? PrepareRoomArt(int roomId, bool evening)
    {
        var key = new RoomArtKey(roomId, evening);
        if (_roomArt.ContainsKey(key) || !Rooms.TryGetValue(roomId, out var room))
            return null;

        var cachedBackdrops = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var backdrop in room.Backdrops)
        {
            CaptureBackdrop(backdrop.File);
            if (evening)
                CaptureBackdrop("U_" + backdrop.File);
        }
        bool readNavigation = !_navigation.ContainsKey(roomId);

        return () => ReadPreparedRoomArt(key, room, cachedBackdrops, readNavigation);

        void CaptureBackdrop(string file)
        {
            if (_backdropTextures.TryGetValue($"{Artwork}/{file}", out var texture))
                cachedBackdrops[file] = texture is not null;
        }
    }

    private static PreparedRoomArt? ReadPreparedRoomArt(RoomArtKey key, Room room, Dictionary<string, bool> cachedBackdrops, bool readNavigation)
    {
        var images = new Dictionary<string, Image?>(StringComparer.OrdinalIgnoreCase);
        PreparedRoomArt? prepared = null;
        try
        {
            foreach (var backdrop in room.Backdrops)
            {
                if (key.Evening && ReadBackdrop("U_" + backdrop.File))
                    continue;

                if (!ReadBackdrop(backdrop.File) && backdrop.Mode == BackdropMode.Base)
                    return prepared = new(key, images, null, null);
            }

            var model = ReadRoomModel(room, key.Evening);
            var navigation = readNavigation ? ReadNavigation(room) : null;

            return prepared = new(key, images, model, navigation);
        }
        catch (Exception error) when (IsRoomAssetError(error) || error is UnauthorizedAccessException)
        {
            // A direct room load still handles failed assets and reports their errors.
            return null;
        }
        finally
        {
            if (prepared is null)
                DisposeBackdropImages(images.Values);
        }

        bool ReadBackdrop(string file)
        {
            if (cachedBackdrops.TryGetValue(file, out bool available))
                return available;

            if (!images.TryGetValue(file, out var image))
            {
                image = Assets.DecodeTextureImage(Assets.Instance.ReadMember(Artwork, file), file);
                images.Add(file, image);
            }

            return image is not null;
        }
    }

    internal void CachePreparedRoomArt(PreparedRoomArt? prepared)
    {
        if (prepared is null)
            return;

        using (prepared)
        {
            prepared.ApplyInitialTables(this);
            var key = prepared.Key;
            if (_roomArt.ContainsKey(key))
                return;

            try
            {
                foreach (var (file, image) in prepared.Backdrops)
                {
                    string textureKey = $"{Artwork}/{file}";
                    if (_backdropTextures.ContainsKey(textureKey))
                        continue;

                    var texture = image is null ? null : ImageTexture.CreateFromImage(image);
                    if (texture is not null)
                        texture.ResourceName = file;

                    _backdropTextures.Add(textureKey, texture);
                }

                if (prepared.Navigation is { } navigation)
                    _navigation.TryAdd(key.RoomId, navigation);

                LoadRoomArt(key, Rooms[key.RoomId], prepared);
            }
            catch (Exception error) when (IsRoomAssetError(error))
            {
                // Entering the room reports an asset failure if it is still present.
            }
        }
    }

    private static void DisposeBackdropImages(IEnumerable<Image?> images)
    {
        foreach (var image in images)
            image?.Dispose();
    }

    public override void _ExitTree()
    {
        foreach (var art in _roomArt.Values)
            art.Geometry?.Free();

        _roomArt.Clear();
        _backdropTextures.Clear();
        _navigation.Clear();
        Assets.Instance?.ClearDecodedArchiveCache();
    }

    internal bool ShowRoom(int roomId, bool evening = false, string? crossing = null)
    {
        if (roomId is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
        {
            return ShowHomeBackdrop(roomId, evening);
        }

        if (!Rooms.TryGetValue(roomId, out var room))
        {
            return false;
        }

        var layers = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore
        };
        try
        {
            var art = LoadRoomArt(new(roomId, evening), room);
            if (art is null)
            {
                layers.Free();

                return false;
            }
            foreach (var (backdrop, texture) in art.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground)
                    continue;

                var image = AddBackdrop(layers, backdrop, texture);
                if (backdrop.Mode == BackdropMode.Additive)
                    image.Material = new CanvasItemMaterial
                    {
                        BlendMode = CanvasItemMaterial.BlendModeEnum.Add
                    };
            }

            var hint = new TextureRect
            {
                Name = "DoorHint",
                Visible = false,
                MouseFilter = MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            };
            var viewport = AddViewport(layers);
            var camera = MakeCamera(room.Camera);
            viewport.AddChild(camera);
            if (art.Geometry is { } geometry)
                viewport.AddChild(geometry.Duplicate());

            var actorRoot = new Node3D
            {
                Name = "Actors"
            };
            viewport.AddChild(actorRoot);
            var navigation = Navigation(roomId);
            var arrival = crossing is null ? null : Reciprocal(_roomId, roomId, crossing);
            if (crossing is not null && arrival is null)
            {
                layers.Free();

                return false;
            }
            var spawn = arrival is { } anchor ? Upright(anchor)
                : roomId == _roomId ? SpawnTransform : FindSpawn(roomId, navigation, camera);
            foreach (var (backdrop, texture) in art.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground)
                    AddBackdrop(layers, backdrop, texture);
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

            if (room.ClubChange is { } clubChange)
                AddClubChange(layers, clubChange, hint);

            layers.AddChild(hint);
            _layers?.Hide();
            _layers?.QueueFree();
            AddChild(layers);
            layers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _layers = layers;
            _camera = camera;
            _roomId = roomId;
            ActorRoot = actorRoot;
            SpawnTransform = spawn;
            ArrivalPath = [];

            return true;
        }
        catch (Exception error) when (IsRoomAssetError(error))
        {
            layers.Free();
            string roomLoadFailureMessage = $"Could not load AA2 room {roomId}. {error.Message}";
            GD.PushWarning(roomLoadFailureMessage);

            return false;
        }
    }

    private RoomArt? LoadRoomArt(RoomArtKey key, Room room, PreparedRoomArt? prepared = null)
    {
        if (_roomArt.TryGetValue(key, out var art))
            return art;

        var backdrops = new List<LoadedBackdrop>();
        Texture2D? additive = null;
        foreach (var backdrop in room.Backdrops)
        {
            if (LoadBackdrop(backdrop.File, key.Evening) is not { } texture)
            {
                if (backdrop.Mode == BackdropMode.Base)
                    return null;

                continue;
            }

            backdrops.Add(new(backdrop, texture));
            if (backdrop.Mode == BackdropMode.Additive && backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
                additive = texture;
        }

        Node3D? geometry = null;
        var model = prepared is null ? ReadRoomModel(room, key.Evening) : prepared.Model;
        if (model is not null)
            geometry = new CampusRoomGeometry(model, additive).Build();

        art = new(backdrops, geometry);
        _roomArt.Add(key, art);

        return art;
    }

    private static XxModel? ReadRoomModel(Room room, bool evening)
    {
        return room.Model.Length > 0 && ReadVariant(room.Model, evening) is { } model ? Assets.Instance.ReadModel(model) : null;
    }

    private static bool IsRoomAssetError(Exception error)
    {
        return error is IOException or ArgumentException or InvalidDataException or NotSupportedException;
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
            if (registration.Length < RoomRegistrationColumns || !int.TryParse(registration[0], out int roomId) ||
                roomId is < 0 or > (int)CampusRoom.Karaoke || roomId >= cameras.Length)
            {
                continue;
            }

            var rows = ReadRows(registration[2]);
            int end2DRowIndex = Array.FindIndex(
                rows,
                row => row[0] == "END_2D");
            int end3DRowIndex = Array.FindIndex(
                rows,
                row => row[0] == "END_3D");
            if (end2DRowIndex < 1 || end3DRowIndex != end2DRowIndex + 2 ||
                !ReadNumbers(
                    cameras[roomId],
                    0,
                    CameraValueCount,
                    out var camera) || camera[0] is <= 0 or >= Mathf.Pi)
            {
                continue;
            }

            var backdrops = new List<Backdrop>();
            foreach (var backdropRow in rows[..end2DRowIndex])
            {
                if (!ReadNumbers(
                    backdropRow,
                    1,
                    BackdropValueCount,
                    out var backdropValues) || backdropValues[0] <= 0 || backdropValues[1] <= 0 ||
                    backdropValues[4] is not ((int)BackdropMode.Base or (int)BackdropMode.Additive or (int)BackdropMode.Foreground))
                {
                    continue;
                }

                global::System.Collections.Generic.List<global::CampusRoomView.Backdrop> backdropLayers = backdrops;
                string backdropFile = backdropRow[0];
                global::Godot.Rect2 backdropBounds = new Rect2(
                    backdropValues[2],
                    backdropValues[3],
                    backdropValues[0],
                    backdropValues[1]);
                BackdropMode backdropMode = (BackdropMode)(int)backdropValues[4];
                global::CampusRoomView.Backdrop backdropLayer = new Backdrop(backdropFile, backdropBounds, backdropMode);
                backdropLayers.Add(backdropLayer);
            }
            if (!backdrops.Any(
                backdrop => backdrop.Mode == BackdropMode.Base))
            {
                continue;
            }

            var carriers = rows[end2DRowIndex + 1];
            var doors = new List<Door>();
            Hotspot? statue = null;
            Clothes? clothes = null;
            Hotspot? clubChange = null;
            string hotspotTableFile = registration[1] + "_2D.lst";
            foreach (var hotspotRow in ReadRows(hotspotTableFile))
            {
                if (hotspotRow.Length < HotspotMinimumColumns || !ReadNumbers(
                    hotspotRow,
                    1,
                    HotspotBoundsCount,
                    out var bounds) ||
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
                Vector2? hint = ReadNumbers(
                    hotspotRow,
                    HotspotHintColumn,
                    HotspotHintValueCount,
                    out var label) ? new Vector2(label[0], label[1]) : null;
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
                    var door = new Door(
                        destination,
                        area,
                        anchors,
                        hint,
                        RequiresFollower: requiresFollower);
                    doors.Add(door);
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
                    door => !door.RequiresFollower)
                .Select(
                    door => door.Destination)
                .Distinct()
                .ToArray();
            global::CampusRoomView.Backdrop[] roomBackdrops = backdrops.ToArray();
            string modelMember = model;
            string navigationMember = navigation;
            string routeTableFile = registration[3];
            string localRoutesFile = registration[4];
            float[] cameraValues = camera;
            global::CampusRoomView.Door[] roomDoors = doors.ToArray();
            var room = new Room(
                roomBackdrops,
                modelMember,
                navigationMember,
                new(wanderGroup, exitGroup, seatGroup),
                routeTableFile,
                localRoutesFile,
                cameraValues,
                roomDoors,
                exits,
                statue,
                clothes)
            {
                ClubChange = clubChange
            };
            rooms.TryAdd(roomId, room);
        }

        return rooms;
    }

    private static string MemberName(string[] row, int columnIndex)
    {
        return columnIndex < row.Length && row[columnIndex] != "-1" ? row[columnIndex] : "";
    }

    private static string[][] ReadRows(string file)
    {
        var tableBytes = Assets.Instance.ReadMember(Tables, file);

        return tableBytes is null ? [] : ShiftJis.GetString(tableBytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(
                line => line.TrimEnd('\r').Split('\t'))
            .ToArray();
    }

    private static bool ReadNumbers(
        string[] row,
        int firstColumn,
        int valueCount,
        out float[] values)
    {
        values = new float[valueCount];
        if (row.Length < firstColumn + valueCount)
        {
            return false;
        }

        for (int valueIndex = 0; valueIndex < valueCount; valueIndex++)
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

    private static byte[]? ReadVariant(string file, bool evening)
    {
        byte[]? alternate = null;
        if (evening)
        {
            var alternateAssets = Assets.Instance;
            string variantFile = "U_" + file;
            alternate = alternateAssets.ReadMember(Artwork, variantFile);
        }
        if (alternate is not null)
        {
            return alternate;
        }

        return Assets.Instance.ReadMember(Artwork, file);
    }

    private Texture2D? LoadBackdrop(string file, bool evening)
    {
        var assets = Assets.Instance;
        if (evening && assets.Texture(Artwork, "U_" + file, _backdropTextures) is { } alternate)
            return alternate;

        return assets.Texture(Artwork, file, _backdropTextures);
    }

    internal Control CreateEncounterBackdrop(
        int roomId,
        bool evening,
        int initiator,
        int recipient)
    {
        var layers = new Control
        {
            Name = "CampusBackdrop",
            MouseFilter = MouseFilterEnum.Ignore
        };
        if (!Rooms.TryGetValue(roomId, out var room))
        {
            AddPrivateBackdrop(layers, roomId, evening);

            return layers;
        }
        foreach (var backdrop in room.Backdrops.Where(
            layer => layer.Mode != BackdropMode.Foreground))
        {
            if (LoadBackdrop(backdrop.File, evening) is not { } texture)
            {
                continue;
            }

            var image = AddBackdrop(layers, backdrop, texture);
            if (backdrop.Mode == BackdropMode.Additive)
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
        if (roomId == _roomId && _layers?.GetNodeOrNull<TextureRect>("RoomGeometry") is { Texture: { } liveRoom })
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
            layer => layer.Mode == BackdropMode.Foreground))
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
        var viewportImage = new TextureRect
        {
            Name = "RoomGeometry",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        parent.AddChild(viewportImage);
        viewportImage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var viewport = new SubViewport
        {
            Size = FrameSize,
            OwnWorld3D = true,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible,
        };
        viewportImage.AddChild(viewport);
        ViewportResolution.FitWindow(viewport, FrameSize);
        viewportImage.Texture = viewport.GetTexture();

        return viewport;
    }

    private static Camera3D MakeCamera(float[] cameraValues)
    {
        global::Godot.Vector3 xAxis = Vector3.Right;
        float xRotationRadians = Mathf.DegToRad(cameraValues[4]);
        var xRotation = new Basis(xAxis, xRotationRadians);
        global::Godot.Vector3 yAxis = Vector3.Up;
        float yRotationRadians = Mathf.DegToRad(cameraValues[5]);
        var yRotation = new Basis(yAxis, yRotationRadians);
        global::Godot.Vector3 zAxis = Vector3.Back;
        float zRotationRadians = Mathf.DegToRad(cameraValues[6]);
        var zRotation = new Basis(zAxis, zRotationRadians);

        var camera = new Camera3D
        {
            Name = "RoomCamera",
            Current = true,
            Near = RoomCameraNear,
            Far = RoomCameraFar,
            Fov = Mathf.RadToDeg(cameraValues[0]),
            KeepAspect = Camera3D.KeepAspectEnum.Height,
        };
        var basis = zRotation * yRotation * xRotation;
        var position = new Vector3(cameraValues[1], cameraValues[2], cameraValues[3]);
        camera.Transform = new Transform3D(basis, position);

        return camera;
    }

    private CampusRoomNavigation? Navigation(int roomId)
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

    private static CampusRoomNavigation? ReadNavigation(Room room)
    {
        if (room.Navigation.Length == 0 || Assets.Instance.ReadMember(Artwork, room.Navigation) is not { } navigationBytes)
            return null;

        var navigationModel = Assets.Instance.ReadModel(navigationBytes);

        return new(navigationModel, room.AnchorGroups, ReadRows(room.LocalRoutes));
    }

    private Transform3D? Reciprocal(int origin, int destination, string exitFrame)
    {
        if (!Rooms.TryGetValue(destination, out var room) || Navigation(destination) is not { } navigation)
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

    private Transform3D FindSpawn(int roomId, CampusRoomNavigation? navigation, Camera3D camera)
    {
        if (navigation is null)
        {
            return Transform3D.Identity;
        }
        // This authored anchor is closest to the player's feet in the native morning station capture.
        if (roomId == (int)CampusRoom.Station && _roomId < 0 && navigation.TryAnchor("MP39_URO_GC_07", out var arrival))
        {
            return Upright(arrival);
        }

        global::Godot.Transform3D spawnPose = navigation.WanderPoints.OrderBy(
            pose => FrameDistance(camera, pose.Origin))
            .FirstOrDefault(Transform3D.Identity);

        return Upright(
            spawnPose);
    }

    private static Transform3D Upright(Transform3D pose)
    {
        global::Godot.Vector3 upAxis = Vector3.Up;
        float yawRadians = Mathf.Atan2(pose.Basis.Z.X, pose.Basis.Z.Z);
        global::Godot.Basis yawBasis = new Basis(upAxis, yawRadians);

        return new(yawBasis, pose.Origin);
    }

    private static float FrameDistance(Camera3D camera, Vector3 world)
    {
        return Project(camera, world).DistanceSquaredTo(SpawnFocus);
    }

    private static Vector2 Project(Camera3D camera, Vector3 world)
    {
        var local = camera.Transform.AffineInverse() * world;
        if (local.Z >= -camera.Near)
        {
            return new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        }

        float halfAngle = Mathf.DegToRad(camera.Fov) * 0.5f;
        float halfHeight = -local.Z * Mathf.Tan(halfAngle);
        float halfWidth = halfHeight * FrameSize.X / FrameSize.Y;

        float normalizedScreenX = 0.5f + local.X / (2 * halfWidth);
        float normalizedScreenY = 0.5f - local.Y / (2 * halfHeight);

        return new Vector2(normalizedScreenX, normalizedScreenY);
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

            var classmateHandler = ClassmatePressed;
            bool classmatePressed = false;
            if (classmateHandler is not null)
            {
                var position = GetLocalMousePosition();
                classmatePressed = classmateHandler(position);
            }
            if (classmatePressed)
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
            finally
            {
                _clickedDoor = null;
            }
        };
        button.MouseEntered += () =>
        {
            if (door.HintPosition is not { } position || door.RequiresFollower && HasFollower?.Invoke() != true)
            {
                return;
            }

            FormattableString hintName = $"mpsp_00_00_{door.Destination:D2}.tga";
            string file = FormattableString.Invariant(hintName);
            hint.Texture = Assets.Instance.Texture(file);
            hint.Position = position;
            if (hint.Texture is { } texture)
            {
                hint.Size = texture.GetSize() * HintScale;
            }

            hint.Visible = hint.Texture is not null;
        };
        button.MouseExited += hint.Hide;
        if (door.RequiresFollower)
        {
            var controls = (button, hint);
            _specialDoorButtons.Add(controls);
            RefreshSpecialDoors();
        }
        parent.AddChild(button);
    }

    private void AddStatue(Control parent, Hotspot statue, TextureRect hint)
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
            var classmateHandler = ClassmatePressed;
            bool classmatePressed = false;
            if (classmateHandler is not null)
            {
                var position = GetLocalMousePosition();
                classmatePressed = classmateHandler(position);
            }
            if (!classmatePressed)
            {
                StatueSelected?.Invoke();
            }
        };
        button.MouseEntered += () => ShowHotspotHint(hint, "mpsp_01_00_00.tga", statue.HintPosition, HintScale);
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
                hint.Size = texture.GetSize() * HintScale;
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

    private void AddClubChange(Control parent, Hotspot clubChange, TextureRect hint)
    {
        var button = new TextureButton
        {
            Name = "ChangeClub",
            AccessibilityName = "Change club",
            Position = clubChange.Bounds.Position,
            Size = clubChange.Bounds.Size,
            IgnoreTextureSize = true,
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        button.Pressed += OnPressed;
        button.MouseEntered += OnMouseEntered;
        button.MouseExited += hint.Hide;
        parent.AddChild(button);

        void OnPressed()
        {
            if (CanChangeClub?.Invoke() != true || ClassmatePressed?.Invoke(GetLocalMousePosition()) == true)
                return;

            hint.Hide();
            ClubChangeSelected?.Invoke();
        }

        void OnMouseEntered()
        {
            if (CanChangeClub?.Invoke() == true)
                ShowHotspotHint(hint, "mpsp_06_00_00.tga", clubChange.HintPosition);
        }
    }

    private static void ShowHotspotHint(TextureRect hint, string file, Vector2 position, float scale = 1f)
    {
        hint.Texture = Assets.Instance.Texture(file);
        hint.Position = position;
        if (hint.Texture is { } texture)
            hint.Size = texture.GetSize() * scale;

        hint.Visible = hint.Texture is not null;
    }
}
