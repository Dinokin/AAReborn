using Godot;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering;
using static AAReborn.Content.Original.OriginalCampusRooms;

namespace AAReborn.Ui.Campus;

internal readonly record struct CampusPointerRay(Vector3 Origin, Vector3 Direction);

public partial class CampusRoomView : Control
{
    private const float VisibleFrameLeft = 0.10f;
    private const float VisibleFrameRight = 0.90f;
    private const float VisibleFrameTop = 0.20f;
    private const float VisibleFrameBottom = 0.88f;
    private const float RoomCameraNear = 0.5f;
    private const float RoomCameraFar = 10000;
    private const float HintScale = 0.5f;
    private static readonly Vector2 SpawnFocus = new(0.52f, 0.73f);

    private static readonly Vector2I FrameSize = new(1280, 720);

    internal readonly record struct RoomArtKey(int RoomId, bool Evening);
    private sealed record LoadedBackdrop(Backdrop Definition, Texture2D Texture);
    private sealed record RoomArt(IReadOnlyList<LoadedBackdrop> Backdrops, Node3D? Geometry);
    internal sealed class PreparedRoomEntry(Control layers, Action attach) : IDisposable
    {
        private bool _attached;
        internal Control Layers => layers;

        internal void Attach()
        {
            attach();
            _attached = true;
        }

        public void Dispose()
        {
            if (!_attached)
                Layers.Free();
        }
    }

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
            view._campusRooms.InstallInitial(_roomDefinitions, _arrivalNavigation);
        }

        public void Dispose()
        {
            DisposeBackdropImages(Backdrops.Values);
        }
    }
    private readonly OriginalCampusRooms _campusRooms = new();
    private readonly Dictionary<RoomArtKey, RoomArt> _roomArt = [];
    private readonly Dictionary<string, Texture2D?> _backdropTextures = new(StringComparer.OrdinalIgnoreCase);
    private Control? _layers;
    private Camera3D? _camera;
    private Door? _clickedDoor;
    private int _roomId = -1;
    private TextureButton? _clothesButton;

    internal int PresentedRoom => _roomId;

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
        if (hotspot is null || _campusRooms.Navigation(_roomId) is not { } navigation || !navigation.TryAnchor(hotspot.Anchor, out pose))
            return new([], pose);

        return new(navigation.PathTo(start, pose.Origin, hotspot.Anchor), pose);
    }

    internal CampusAnchorPath PathToClothes(Vector3 start)
    {
        var pose = Transform3D.Identity;
        if (!Rooms.TryGetValue(_roomId, out var room) || room.Clothes is not { } clothes ||
            _campusRooms.Navigation(_roomId) is not { } navigation || !navigation.TryAnchor(clothes.Anchor, out pose))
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

    private Dictionary<int, Room> Rooms => _campusRooms.Rooms;
    internal IEnumerable<int> RoomIds => Rooms.Keys;
    internal CampusRoomRoutes Routes => _campusRooms.Routes;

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
        if (_campusRooms.Navigation(_roomId) is not { } navigation || PointerRay(position) is not { } ray)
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

    internal float? FloorHeight(Vector3 position)
    {
        return Routes.FloorHeight(_roomId, position);
    }

    internal IReadOnlyList<Transform3D> ClassmateSpawns(int roomId)
    {
        if (!Rooms.TryGetValue(roomId, out var room) || _campusRooms.Navigation(roomId) is not { } navigation)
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
                    CampusRoomRoutes.Upright)
                .ToArray();
        }
        finally
        {
            camera.Free();
        }
    }

    internal IReadOnlyList<Vector3> PathToClassmate(Vector3 start, Vector3 destination)
    {
        return Routes.PathToClassmate(_roomId, start, destination);
    }

    internal IReadOnlyList<Vector3> PathIntoView(Vector3 start)
    {
        if (_camera is not { } camera || IsInView(start) || _campusRooms.Navigation(_roomId) is not { } navigation)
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
        return Routes.PathToDoor(_roomId, start, destination, _clickedDoor?.Route);
    }

    internal IReadOnlyList<Vector3> PathToSpecialDoor(Vector3 start, int destination)
    {
        return Routes.PathToSpecialDoor(_roomId, start, destination, _clickedDoor?.Route);
    }

    internal bool TryKaraokeSeat(int chairIndex, out Transform3D pose)
    {
        pose = default;

        if (_campusRooms.Navigation((int)CampusRoom.Karaoke) is not { } navigation)

            return false;

        string anchorName = $"MP40_isu_GC_{chairIndex:00}";

        return navigation.TryAnchor(anchorName, out pose);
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
        bool readNavigation = !_campusRooms.HasNavigation(roomId);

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
                    _campusRooms.InstallNavigation(key.RoomId, navigation);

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
        _campusRooms.ClearNavigation();
        Assets.Instance?.ClearDecodedArchiveCache();
    }

    internal bool ShowRoom(int roomId, bool evening = false, string? crossing = null)
    {
        if (roomId is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
            return ShowHomeBackdrop(roomId, evening);

        using var entry = PrepareRoomForEntry(roomId, evening, crossing);
        if (entry is null)
            return false;

        entry.Attach();

        return true;
    }

    internal PreparedRoomEntry? PrepareRoomForEntry(int roomId, bool evening, string? crossing = null)
    {
        if (!Rooms.TryGetValue(roomId, out var room))
            return null;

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

                return null;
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
            var navigation = _campusRooms.Navigation(roomId);
            var arrival = crossing is null ? null : Routes.Reciprocal(_roomId, roomId, crossing);
            if (crossing is not null && arrival is null)
            {
                layers.Free();

                return null;
            }
            var spawn = arrival is { } anchor ? CampusRoomRoutes.Upright(anchor)
                : roomId == _roomId ? SpawnTransform : FindSpawn(roomId, navigation, camera);
            foreach (var (backdrop, texture) in art.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground)
                    AddBackdrop(layers, backdrop, texture);
            }

            var specialDoors = new List<(TextureButton Button, TextureRect Hint)>();
            foreach (var door in room.Doors)
            {
                if (door.RequiresFollower || CanShowRoom(door.Destination))
                {
                    AddDoor(layers, door, hint, specialDoors);
                }
            }

            if (room.Statue is { } statue)
            {
                AddStatue(layers, statue, hint);
            }

            var clothesButton = room.Clothes is { } clothes ? AddClothes(layers, clothes, hint) : null;

            if (room.ClubChange is { } clubChange)
                AddClubChange(layers, clubChange, hint);

            layers.AddChild(hint);

            return new(layers, Attach);

            void Attach()
            {
                _specialDoorButtons.Clear();
                _specialDoorButtons.AddRange(specialDoors);
                _clothesButton = clothesButton;
                RefreshSpecialDoors();
                RefreshClothesControl();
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
            }
        }
        catch (Exception error) when (IsRoomAssetError(error))
        {
            layers.Free();
            string roomLoadFailureMessage = $"Could not load AA2 room {roomId}. {error.Message}";
            GD.PushWarning(roomLoadFailureMessage);

            return null;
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
                {
                    // DEVIATION: original AAReborn cached missing base art. Entry now retries reading it. Reason: a backdrop can become available later.
                    _backdropTextures.Remove($"{Artwork}/{backdrop.File}");
                    if (key.Evening)
                        _backdropTextures.Remove($"{Artwork}/U_{backdrop.File}");

                    return null;
                }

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

    private Transform3D FindSpawn(int roomId, CampusRoomNavigation? navigation, Camera3D camera)
    {
        if (navigation is null)
        {
            return Transform3D.Identity;
        }
        // This authored anchor is closest to the player's feet in the native morning station capture.
        if (roomId == (int)CampusRoom.Station && _roomId < 0 && navigation.TryAnchor("MP39_URO_GC_07", out var arrival))
        {
            return CampusRoomRoutes.Upright(arrival);
        }

        global::Godot.Transform3D spawnPose = navigation.WanderPoints.OrderBy(
            pose => FrameDistance(camera, pose.Origin))
            .FirstOrDefault(Transform3D.Identity);

        return CampusRoomRoutes.Upright(
            spawnPose);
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

    private void AddDoor(Control parent, Door door, TextureRect hint, List<(TextureButton Button, TextureRect Hint)> specialDoors)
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
            specialDoors.Add((button, hint));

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

    private TextureButton AddClothes(Control parent, Clothes clothes, TextureRect hint)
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

        return button;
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
