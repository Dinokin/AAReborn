using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering;
using Godot;
using static AAReborn.Content.Original.OriginalCampusRooms;

namespace AAReborn.Ui.Campus;

internal readonly record struct CampusPointerRay(Vector3 Origin, Vector3 Direction);

public partial class CampusRoomView : Control
{
    private const float VisibleFrameLeft = 0.10f;
    private const float VisibleFrameRight = 0.90f;
    private const float VisibleFrameTop = 0.20f;
    private const float VisibleFrameBottom = 0.88f;
    private const float RoomCameraFar = 10000;
    private const int RecentRoomLimit = 16;
    private static readonly RoomFrame OriginalFrame = new(new Rect2(-UiLayout.Frame / 2, UiLayout.Frame), UiLayout.Frame.X);
    private readonly Dictionary<string, Texture2D?> _backdropTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RoomArtKey> _recentRooms = new(RecentRoomLimit);
    private readonly HashSet<Texture2D> _retainedBackdrops = [];
    private readonly Dictionary<RoomArtKey, RoomArt> _roomArt = [];
    private bool _artChanged;
    private RoomFrame _artworkFrame = OriginalFrame;
    private Camera3D? _camera;
    private Door? _clickedDoor;
    private TextureButton? _clothesButton;
    private Control? _layers;
    private float _roomFov;

    internal int PresentedRoom { get; private set; } = -1;
    internal bool PresentedEvening { get; private set; }

    internal Node3D? ActorRoot { get; private set; }

    internal Transform3D SpawnTransform { get; private set; } = Transform3D.Identity;

    internal IReadOnlyList<Vector3> ArrivalPath { get; private set; } = [];

    internal Func<bool>? HasFollower { get; set; }

    internal Func<bool>? CanChangeClothes { get; set; }

    internal Func<bool>? CanChangeClub { get; set; }

    internal Func<Vector2, bool>? ClassmatePressed { get; set; }

    private Dictionary<int, Room> Rooms => CampusRooms.Rooms;
    internal CampusRoomRoutes Routes => CampusRooms.Routes;

    internal OriginalCampusRooms CampusRooms { get; } = new();

    internal event Action<int>? DoorSelected;
    internal event Action<int>? SpecialDoorSelected;
    internal event Action<Vector2>? FloorSelected;
    internal event Action? StatueSelected;
    internal event Action? ClothesSelected;
    internal event Action? ClubChangeSelected;

    internal CampusAnchorPath PathToStatue(Vector3 start) => PathToHotspot(start, Rooms.GetValueOrDefault(PresentedRoom)?.Statue);

    internal CampusAnchorPath PathToClubDesk(Vector3 start) => PathToHotspot(start, Rooms.GetValueOrDefault(PresentedRoom)?.ClubChange);

    private CampusAnchorPath PathToHotspot(Vector3 start, Hotspot? hotspot)
    {
        Transform3D pose = Transform3D.Identity;

        if (hotspot is null || CampusRooms.Navigation(PresentedRoom) is not { } navigation || !navigation.TryAnchor(hotspot.Anchor, out pose))
            return new CampusAnchorPath([], pose);

        return new CampusAnchorPath(navigation.PathTo(start, pose.Origin, hotspot.Anchor), pose);
    }

    internal CampusAnchorPath PathToClothes(Vector3 start)
    {
        Transform3D pose = Transform3D.Identity;

        if (!Rooms.TryGetValue(PresentedRoom, out Room? room) || room.Clothes is not { } clothes || CampusRooms.Navigation(PresentedRoom) is not { } navigation || !navigation.TryAnchor(clothes.Anchor, out pose))
            return new CampusAnchorPath([], pose);

        IReadOnlyList<Vector3> points = navigation.PathTo(start, pose.Origin, clothes.Anchor);

        return new CampusAnchorPath(points, pose);
    }

    internal void SetHotspotsVisible(bool visible)
    {
        if (_layers?.GetNodeOrNull<Control>("Hotspots") is not { } hotspots)
            return;

        hotspots.Visible = visible;

        if (!visible)
            hotspots.GetNode<CampusIndicator>("DoorHint").Hide();
    }

    internal void RefreshClothesControl()
    {
        if (_clothesButton is not null)
            _clothesButton.Disabled = CanChangeClothes?.Invoke() != true;
    }

    internal bool CanShowRoom(int roomId) => Rooms.ContainsKey(roomId);

    public override void _GuiInput(InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mouse)
            return;

        if (ClassmatePressed?.Invoke(mouse.Position) != true)
            FloorSelected?.Invoke(mouse.Position);

        AcceptEvent();
    }

    internal IReadOnlyList<Vector3> PathToFloor(Vector3 start, Vector2 position)
    {
        if (CampusRooms.Navigation(PresentedRoom) is not { } navigation || PointerRay(position) is not { } ray)
            return [];

        return navigation.FloorAt(ray.Origin, ray.Direction) is { } point ? navigation.PathTo(start, point) : [];
    }

    internal Vector2? ProjectSubtitleAnchor(Vector3 worldPoint, Vector2 displaySize)
    {
        if (_camera is not { } camera || !camera.IsPositionInFrustum(worldPoint))
            return null;

        Rect2 renderRect = camera.GetViewport().GetVisibleRect();
        Vector2 projected = camera.UnprojectPosition(worldPoint);

        Vector2 centered = (projected - renderRect.GetCenter()) / renderRect.Size.Y;
        centered.X /= _artworkFrame.ViewportWidthFactor;
        Vector2 anchor = displaySize / 2 + centered * displaySize.Y;

        return new Rect2(Vector2.Zero, displaySize).HasPoint(anchor) ? anchor : null;
    }

    internal CampusPointerRay? PointerRay(Vector2 position)
    {
        if (_camera is null || Size.X <= 0 || Size.Y <= 0)
            return null;

        Rect2 frame = _artworkFrame.Fit(Size);
        Vector2 normalized = (position * 2 - Size - frame.GetCenter() * 2) / frame.Size.Y;
        float halfVerticalFovRadians = Mathf.DegToRad(_roomFov) * 0.5f;
        float tangent = Mathf.Tan(halfVerticalFovRadians);
        float cameraRayX = normalized.X * tangent * _artworkFrame.ViewportWidthFactor;
        float cameraRayY = -normalized.Y * tangent;
        var direction = new Vector3(cameraRayX, cameraRayY, -1);
        Vector3 origin = _camera.Transform.Origin;
        Vector3 ray = (_camera.Transform.Basis * direction).Normalized();

        return new CampusPointerRay(origin, ray);
    }

    internal IReadOnlyList<Vector3> PathToClassmate(Vector3 start, Vector3 destination) => Routes.PathToClassmate(PresentedRoom, start, destination);

    internal IReadOnlyList<Vector3> PathIntoView(Vector3 start)
    {
        Vector2 canvas = Size;
        Rect2 frame = _artworkFrame.Fit(canvas);

        if (_camera is not { } camera || IsInView(start) || CampusRooms.Navigation(PresentedRoom) is not { } navigation)
            return [];

        // Some reciprocal doors enter from beyond the fixed camera. Continue to a native URO anchor.
        IOrderedEnumerable<Vector3> candidates = navigation.WanderPoints.Select(point => point.Origin).Where(IsInView).OrderBy(start.DistanceSquaredTo);

        foreach (Vector3 candidate in candidates)
        {
            IReadOnlyList<Vector3> path = navigation.PathTo(start, candidate);

            if (path.Count > 0)
                return path;
        }

        return [];

        bool IsInView(Vector3 position)
        {
            Vector2 screen = RoomCameraFrame.Project(camera.Transform, _roomFov, position);

            screen = Vector2.One / 2 + (frame.Position + screen * frame.Size) / canvas;

            return screen.X is >= VisibleFrameLeft and <= VisibleFrameRight && screen.Y is >= VisibleFrameTop and <= VisibleFrameBottom;
        }
    }

    internal CampusDoorPath PathToDoor(Vector3 start, int destination) => Routes.PathToDoor(PresentedRoom, start, destination, _clickedDoor?.Route);

    internal IReadOnlyList<Vector3> PathToSpecialDoor(Vector3 start, int destination) => Routes.PathToSpecialDoor(PresentedRoom, start, destination, _clickedDoor?.Route);

    internal Func<PreparedRoomArt?>? PrepareRoomArt(int roomId, bool evening)
    {
        var key = new RoomArtKey(roomId, evening);

        if (_roomArt.ContainsKey(key) || !Rooms.TryGetValue(roomId, out Room? room))
            return null;

        Dictionary<string, bool> cachedBackdrops = CachedBackdrops(room.Backdrops, evening);
        bool readNavigation = !CampusRooms.HasNavigation(roomId);

        return () => ReadPreparedRoomArt(key, new RoomRead(room.Backdrops, room, readNavigation), cachedBackdrops);
    }

    internal Task<PreparedRoomArt?>? PrepareEncounterBackdrop(int roomId, bool evening, CancellationToken cancellation)
    {
        Backdrop[] layers;

        try
        {
            layers = Rooms.TryGetValue(roomId, out Room? room) ? room.Backdrops : ReadPrivateBackdrops(roomId).ToArray();
        }
        catch (Exception error) when (IsRoomAssetError(error) || error is UnauthorizedAccessException)
        {
            return null;
        }

        Dictionary<string, bool> cached = CachedBackdrops(layers, evening);

        foreach (Backdrop layer in layers)
        {
            if (evening && cached.TryGetValue("U_" + layer.File, out bool available) && available)
                continue;

            if (!cached.ContainsKey(layer.File) || (evening && !cached.ContainsKey("U_" + layer.File)))
                return Assets.Instance.PrepareInBackground(ReadLayers, cancellation);
        }

        return null;

        PreparedRoomArt? ReadLayers(CancellationToken stop) => ReadPreparedRoomArt(new RoomArtKey(roomId, evening), new RoomRead(layers, null, false), cached, stop);
    }

    private Dictionary<string, bool> CachedBackdrops(Backdrop[] layers, bool evening)
    {
        var cachedBackdrops = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        foreach (Backdrop backdrop in layers)
        {
            CaptureBackdrop(backdrop.File);

            if (evening)
                CaptureBackdrop("U_" + backdrop.File);
        }

        return cachedBackdrops;

        void CaptureBackdrop(string file)
        {
            if (_backdropTextures.TryGetValue($"{Artwork}/{file}", out Texture2D? texture))
                cachedBackdrops[file] = texture is not null;
        }
    }

    private static PreparedRoomArt? ReadPreparedRoomArt(RoomArtKey key, RoomRead request, Dictionary<string, bool> cachedBackdrops, CancellationToken cancellation = default)
    {
        var images = new Dictionary<string, Image?>(StringComparer.OrdinalIgnoreCase);
        PreparedRoomArt? prepared = null;

        try
        {
            foreach (Backdrop backdrop in request.Layers)
            {
                cancellation.ThrowIfCancellationRequested();

                if (key.Evening && ReadBackdrop("U_" + backdrop.File))
                    continue;

                if (!ReadBackdrop(backdrop.File) && backdrop.Mode == BackdropMode.Base)
                    return prepared = new PreparedRoomArt(key, images, null, null);
            }

            if (request.Geometry is not { } room)
                return prepared = new PreparedRoomArt(key, images, null, null);

            XxModel? model = ReadRoomModel(room, key.Evening);
            CampusRoomNavigation? navigation = request.Navigation ? ReadNavigation(room) : null;

            return prepared = new PreparedRoomArt(key, images, model, navigation);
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

            if (!images.TryGetValue(file, out Image? image))
            {
                image = Assets.Instance.ReadTextureImage(Artwork, file);
                images.Add(file, image);
            }

            return image is not null;
        }
    }

    internal void CacheBackdropImages(PreparedRoomArt prepared)
    {
        foreach ((string file, Image? image) in prepared.Backdrops)
        {
            var textureKey = $"{Artwork}/{file}";

            if (_backdropTextures.ContainsKey(textureKey))
                continue;

            ImageTexture? texture = image is null ? null : Assets.CreateTexture(image, file);

            _backdropTextures.Add(textureKey, texture);
        }
    }

    internal void CachePreparedRoomArt(PreparedRoomArt? prepared)
    {
        if (prepared is null)
            return;

        using (prepared)
        {
            prepared.ApplyInitialTables(this);
            RoomArtKey key = prepared.Key;

            if (_roomArt.ContainsKey(key))
                return;

            try
            {
                CacheBackdropImages(prepared);

                if (prepared.Navigation is { } navigation)
                    CampusRooms.InstallNavigation(key.RoomId, navigation);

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
        foreach (Image? image in images)
            image?.Dispose();
    }

    internal void RetainRoomArt(List<RoomArtKey> rooms, bool windowChanged)
    {
        if (!_artChanged && !windowChanged)
            return;

        _artChanged = false;
        var removed = false;

        foreach ((RoomArtKey key, RoomArt art) in _roomArt)
        {
            if (rooms.Contains(key) || _recentRooms.Contains(key))
                continue;

            art.Geometry?.Free();
            _roomArt.Remove(key);
            removed = true;
        }

        if (!removed)
            return;

        // A room can share its base texture with another room or its evening variant.
        foreach (RoomArt art in _roomArt.Values)
        {
            foreach (LoadedBackdrop backdrop in art.Backdrops)
                _retainedBackdrops.Add(backdrop.Texture);
        }

        foreach ((string file, Texture2D? texture) in _backdropTextures)
        {
            if (texture is not null && _retainedBackdrops.Contains(texture))
                continue;

            _backdropTextures.Remove(file);
            texture?.Dispose();
        }

        _retainedBackdrops.Clear();
    }

    public override void _ExitTree()
    {
        foreach (RoomArt art in _roomArt.Values)
            art.Geometry?.Free();

        _roomArt.Clear();
        _recentRooms.Clear();

        foreach (Texture2D? texture in _backdropTextures.Values)
            texture?.Dispose();

        _backdropTextures.Clear();
        CampusRooms.ClearNavigation();
    }

    internal bool ShowRoom(int roomId, bool evening = false, string? crossing = null)
    {
        if (roomId is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
            return ShowHomeBackdrop(roomId, evening);

        using PreparedRoomEntry? entry = PrepareRoomForEntry(roomId, evening, crossing);

        if (entry is null)
            return false;

        entry.Attach();

        return true;
    }

    internal PreparedRoomEntry? PrepareRoomForEntry(int roomId, bool evening, string? crossing = null)
    {
        if (!Rooms.TryGetValue(roomId, out Room? room))
            return null;

        var layers = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore
        };

        try
        {
            RoomArt? art = LoadRoomArt(new RoomArtKey(roomId, evening), room);

            if (art is null)
            {
                layers.Free();

                return null;
            }

            RoomFrame frame = OriginalFrame;

            foreach ((Backdrop backdrop, Texture2D texture) in art.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground)
                    continue;

                frame = AddBackdrop(layers, backdrop, texture, frame);
            }

            var hint = new CampusIndicator
            {
                Name = "DoorHint"
            };

            SubViewport viewport = AddViewport(layers, frame);
            Camera3D camera = MakeCamera(room.Camera);
            float roomFov = camera.Fov;
            viewport.AddChild(camera);
            FitCamera(layers, camera, frame);

            if (art.Geometry is { } geometry)
                viewport.AddChild(geometry.Duplicate());

            var actorRoot = new Node3D
            {
                Name = "Actors"
            };

            viewport.AddChild(actorRoot);

            if (CampusRooms.ArrivalSpawn(roomId, PresentedRoom, SpawnTransform, crossing) is not { } spawn)
            {
                layers.Free();

                return null;
            }

            foreach ((Backdrop backdrop, Texture2D texture) in art.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground)
                    AddBackdrop(layers, backdrop, texture, frame);
            }

            var hotspots = new Control
            {
                Name = "Hotspots",
                MouseFilter = MouseFilterEnum.Ignore
            };

            layers.AddChild(hotspots);
            var specialDoors = new List<TextureButton>();

            foreach (Door door in room.Doors)
            {
                if (door.Route.RequiresFollower || CanShowRoom(door.Route.Destination))
                    AddDoor(hotspots, door, hint, specialDoors);
            }

            if (room.Statue is { } statue)
                AddStatue(hotspots, statue, hint);

            TextureButton? clothesButton = room.Clothes is { } clothes ? AddClothes(hotspots, clothes, hint) : null;

            if (room.ClubChange is { } clubChange)
                AddClubChange(hotspots, clubChange, hint);

            if (frame != OriginalFrame)
                FitHotspots(hotspots, frame);
            else
                UiLayout.CenterFrame(hotspots);

            hotspots.AddChild(hint);

            return new PreparedRoomEntry(layers, Attach);

            void Attach()
            {
                _specialDoorButtons.Clear();
                _specialDoorButtons.AddRange(specialDoors);
                _doorsAvailable = null;
                _clothesButton = clothesButton;
                RefreshSpecialDoors();
                RefreshClothesControl();
                _layers?.Hide();
                _layers?.QueueFree();
                AddChild(layers);
                layers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                _layers = layers;
                _camera = camera;
                _roomFov = roomFov;
                _artworkFrame = frame;
                PresentedRoom = roomId;

                if (PresentedEvening != evening)
                    _recentRooms.Clear();

                PresentedEvening = evening;
                var key = new RoomArtKey(roomId, evening);
                _recentRooms.Remove(key);

                if (_recentRooms.Count == RecentRoomLimit)
                    _recentRooms.RemoveAt(0);

                _recentRooms.Add(key);
                _artChanged = true;
                ActorRoot = actorRoot;
                SpawnTransform = spawn;
                ArrivalPath = [];
            }
        }
        catch (Exception error) when (IsRoomAssetError(error))
        {
            layers.Free();
            var roomLoadFailureMessage = $"Could not load AA2 room {roomId}. {error.Message}";
            GD.PushWarning(roomLoadFailureMessage);

            return null;
        }
    }

    private RoomArt? LoadRoomArt(RoomArtKey key, Room room, PreparedRoomArt? prepared = null)
    {
        if (_roomArt.TryGetValue(key, out RoomArt? art))
            return art;

        var backdrops = new List<LoadedBackdrop>();
        Texture2D? additive = null;
        RoomFrame frame = OriginalFrame;

        foreach (Backdrop backdrop in room.Backdrops)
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

            backdrops.Add(new LoadedBackdrop(backdrop, texture));

            if (backdrop.Mode == BackdropMode.Base && backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
                frame = ArtworkFrame(texture);
            else if (backdrop.Mode == BackdropMode.Additive && backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
                additive = texture;
        }

        Node3D? geometry = null;
        XxModel? model = prepared is null ? ReadRoomModel(room, key.Evening) : prepared.Model;

        if (model is not null)
            geometry = new CampusRoomGeometry(model, additive)
            {
                ArtworkFrame = frame.Source,
                ArtworkWidth = frame.Width
            }.Build();

        art = new RoomArt(backdrops, geometry);
        _roomArt.Add(key, art);
        _artChanged = true;

        return art;
    }

    private static XxModel? ReadRoomModel(Room room, bool evening) => room.Model.Length > 0 && ReadVariant(room.Model, evening) is { } model ? Assets.Instance.ReadModel(model) : null;

    private static bool IsRoomAssetError(Exception error) => error is IOException or ArgumentException or InvalidDataException or NotSupportedException;

    private static byte[]? ReadVariant(string file, bool evening)
    {
        byte[]? alternate = null;

        if (evening)
        {
            Assets alternateAssets = Assets.Instance;
            string variantFile = "U_" + file;
            alternate = alternateAssets.ReadMember(Artwork, variantFile, true);
        }

        if (alternate is not null)
            return alternate;

        return Assets.Instance.ReadMember(Artwork, file);
    }

    private Texture2D? LoadBackdrop(string file, bool evening)
    {
        Assets assets = Assets.Instance;

        if (evening && assets.Texture(Artwork, "U_" + file, _backdropTextures) is { } alternate)
            return alternate;

        return assets.Texture(Artwork, file, _backdropTextures);
    }

    internal static SubViewport CreateBackdropSnapshot(Node parent, int roomId)
    {
        var viewport = new SubViewport
        {
            Size = FrameSize,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            OwnWorld3D = true
        };

        parent.AddChild(viewport);

        try
        {
            var room = new CampusRoomView
            {
                Size = FrameSize
            };

            viewport.AddChild(room);
            Control layers = room.CreateEncounterBackdrop(roomId, false, true);
            room.AddChild(layers);
            viewport.Size = (Vector2I)layers.Size;
            // Keep the rendered texture without retaining the room model or its nested viewport.
            RenderingServer.Singleton.Connect(RenderingServer.SignalName.FramePostDraw, new Callable(room, MethodName.QueueFree), (uint)ConnectFlags.OneShot);

            return viewport;
        }
        catch
        {
            viewport.QueueFree();

            throw;
        }
    }

    internal Control CreateEncounterBackdrop(int roomId, bool evening, bool includeStaticGeometry = false)
    {
        var layers = new Control
        {
            Name = "CampusBackdrop",
            MouseFilter = MouseFilterEnum.Ignore
        };

        if (!Rooms.TryGetValue(roomId, out Room? room))
        {
            RoomFrame home = AddPrivateBackdrop(layers, roomId, evening);

            if (includeStaticGeometry)
                layers.Size = home.PhotoSize;

            return layers;
        }

        RoomFrame frame = OriginalFrame;

        foreach (Backdrop backdrop in room.Backdrops.Where(layer => layer.Mode != BackdropMode.Foreground))
        {
            if (LoadBackdrop(backdrop.File, evening) is not { } texture)
                continue;

            frame = AddBackdrop(layers, backdrop, texture, frame);
        }

        if (includeStaticGeometry)
            layers.Size = frame.PhotoSize;

        // 4F1850 retains the live ordinary-room pass behind the scene. Sharing
        // its viewport texture keeps moving background actors live; duplicating
        // their current meshes here freezes both movement and animation.
        if (roomId == PresentedRoom && _layers?.GetNodeOrNull<TextureRect>("RoomGeometry") is { Texture: { } liveRoom } roomImage)
        {
            var background = new TextureRect
            {
                Name = "LiveRoomGeometry",
                Texture = liveRoom,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = MouseFilterEnum.Ignore
            };

            layers.AddChild(background);
            background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            background.OffsetLeft = roomImage.OffsetLeft;
            background.OffsetRight = roomImage.OffsetRight;
        }
        else if (includeStaticGeometry && room.Model.Length > 0 && LoadRoomArt(new RoomArtKey(roomId, evening), room)?.Geometry is { } geometry)
        {
            SubViewport viewport = AddViewport(layers, frame, frame.PhotoSize);
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
            Camera3D camera = MakeCamera(room.Camera);
            viewport.AddChild(camera);
            FitCamera(layers, camera, frame);
            viewport.AddChild(geometry.Duplicate());
        }

        foreach (Backdrop backdrop in room.Backdrops.Where(layer => layer.Mode == BackdropMode.Foreground))
        {
            if (LoadBackdrop(backdrop.File, evening) is { } texture)
                AddBackdrop(layers, backdrop, texture, frame);
        }

        return layers;
    }

    private static RoomFrame ArtworkFrame(Texture2D texture)
    {
        Vector2 pixels = texture.GetSize();
        Vector2 artwork = UiLayout.ArtworkSize(pixels);

        Vector2 scale = artwork / pixels;
        Rect2 overlay = texture.HasMeta(Assets.ArtworkFrame) ? ToCanvas(texture.GetMeta(Assets.ArtworkFrame).AsRect2()) : OriginalFrame.Source;
        Rect2 projection = texture.HasMeta(Assets.BundledBackground) ? BundledProjection(texture.ResourceName) : default;

        return projection == default ? new RoomFrame(overlay, artwork.X) : new RoomFrame(ToCanvas(projection), artwork.X, overlay);

        Rect2 ToCanvas(Rect2 bounds) => new(bounds.Position * scale - artwork / 2, bounds.Size * scale);
    }

    private static Rect2 BundledProjection(ReadOnlySpan<char> file)
    {
        if (file.StartsWith("U_"))
            file = file[2..];

        // Camera bounds in bundled pixels, weighted toward landmarks near walking anchors and shared across lighting variants.
        return file switch
        {
            "MP00_00.bmp" => new Rect2(320, -2.4f, 2421.4f, 1332.6f),
            "MP01_00.bmp" => new Rect2(354, 0, 2384, 1328),
            "MP02_00.bmp" => new Rect2(298.8f, -0.3f, 2403.7f, 1336.2f),
            "MP03_00.bmp" => new Rect2(383, 91, 2315, 1233),
            "MP04_00.bmp" => new Rect2(175.5f, 2.3f, 2433, 1348.2f),
            "MP05_00.bmp" => new Rect2(328.9f, -0.6f, 2338.4f, 1341.7f),
            "MP06_00.bmp" => new Rect2(335.9f, 0.7f, 2387.7f, 1343.8f),
            "MP08_00.bmp" => new Rect2(328.5f, -0.9f, 2442.1f, 1349),
            "MP09_00.bmp" => new Rect2(407, 80.6f, 2257.3f, 1255.1f),
            "MP10_00.bmp" => new Rect2(360.3f, 6.2f, 2447.1f, 1340.7f),
            "MP11_00.bmp" => new Rect2(363, -0.3f, 2401.7f, 1340.7f),
            "MP13_00.bmp" => new Rect2(266.1f, -5.9f, 2450, 1353.2f),
            "MP15_00.bmp" => new Rect2(292.9f, 7.9f, 2439.4f, 1339.8f),
            "MP16_00.bmp" => new Rect2(322.3f, 21.7f, 2382.2f, 1313),
            "MP21_00.bmp" => new Rect2(286, -6.4f, 2401.6f, 1345.8f),
            "MP23_00.bmp" => new Rect2(353.5f, 0.4f, 2362.9f, 1339.4f),
            "MP27_00.bmp" => new Rect2(286.9f, -1.6f, 2420.2f, 1348.8f),
            "MP28_00.bmp" => new Rect2(161.6f, 7, 2445.6f, 1346.5f),
            "MP30_00.bmp" => new Rect2(274.7f, -12.1f, 2346.5f, 1350.9f),
            "MP32_00.bmp" => new Rect2(290.7f, 13.2f, 2486, 1350.8f),
            "MP38_00.bmp" => new Rect2(372.9f, 0, 2355.8f, 1347.5f),
            "MP39_00.bmp" => new Rect2(383.4f, 13.7f, 2402.6f, 1334.6f),
            _ => default
        };
    }

    private static RoomFrame AddBackdrop(Control parent, Backdrop backdrop, Texture2D texture, RoomFrame frame)
    {
        var image = new TextureRect
        {
            Name = Path.GetFileNameWithoutExtension(backdrop.File),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = texture,
            Position = backdrop.Bounds.Position,
            Size = backdrop.Bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore
        };

        parent.AddChild(image);

        if (backdrop.Mode == BackdropMode.Base && backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
        {
            UiLayout.ExtendArtwork(image);

            return ArtworkFrame(texture);
        }

        // Preserve the artwork's own layer alignment independently of the walking projection.
        RoomFrame overlay = new(frame.OverlaySource ?? frame.Source, frame.Width);

        // Wide foregrounds keep their inner edge fixed at the original overlap.
        float extra = backdrop.Bounds.Size.Y * texture.GetSize().Aspect() - backdrop.Bounds.Size.X;

        if (extra > 1 && (backdrop.Bounds.Position.X == 0 || backdrop.Bounds.End.X == FrameSize.X))
        {
            image.Size += new Vector2(extra, 0);

            if (backdrop.Bounds.Position.X == 0)
                image.Position -= new Vector2(backdrop.Bounds.End.X == FrameSize.X ? extra / 2 : extra, 0);
        }

        Rect2 bounds = new(image.Position, image.Size);
        parent.Resized += FitLayer;
        FitLayer();

        void FitLayer()
        {
            Rect2 fitted = overlay.Fit(parent.Size);
            Vector2 stretch = fitted.Size / UiLayout.Frame;
            image.Position = parent.Size / 2 + fitted.Position + bounds.Position * stretch;
            image.Size = bounds.Size * stretch;
        }

        if (backdrop.Mode == BackdropMode.Additive)
        {
            image.Material = new CanvasItemMaterial
            {
                BlendMode = CanvasItemMaterial.BlendModeEnum.Add
            };
        }
        else if (backdrop.Mode == BackdropMode.Foreground && extra > 1 && (backdrop.Bounds.Position.Y == 0 || backdrop.Bounds.End.Y == FrameSize.Y))
        {
            var edges = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://game/shaders/ui/foreground_edges.gdshader")
            };

            edges.SetShaderParameter("height", bounds.Size.Y * overlay.Source.Size.Y / FrameSize.Y);
            edges.SetShaderParameter("extend_top", backdrop.Bounds.Position.Y == 0);
            edges.SetShaderParameter("extend_bottom", backdrop.Bounds.End.Y == FrameSize.Y);
            image.Material = edges;
        }

        return frame;
    }

    private static void FitCamera(Control layers, Camera3D camera, RoomFrame frame)
    {
        float nearHeight = 2 * camera.Near * Mathf.Tan(Mathf.DegToRad(camera.Fov) / 2);
        layers.Resized += Resize;
        Resize();

        void Resize()
        {
            if (layers.Size.Y <= 0)
                return;

            Rect2 fitted = frame.Fit(layers.Size);
            float unitsPerPixel = nearHeight / fitted.Size.Y;
            Vector2 offset = fitted.GetCenter() * new Vector2(-unitsPerPixel * frame.ViewportWidthFactor, unitsPerPixel);

            if (offset == Vector2.Zero)
                camera.SetPerspective(Mathf.RadToDeg(2 * Mathf.Atan(unitsPerPixel * layers.Size.Y / (2 * camera.Near))), camera.Near, camera.Far);
            else
                camera.SetFrustum(unitsPerPixel * layers.Size.Y, offset, camera.Near, camera.Far);
        }
    }

    private static SubViewport AddViewport(Control parent, RoomFrame frame, Vector2I? logicalSize = null)
    {
        var viewportImage = new TextureRect
        {
            Name = "RoomGeometry",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore
        };

        parent.AddChild(viewportImage);
        viewportImage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var viewport = new SubViewport
        {
            Size = FrameSize,
            OwnWorld3D = true,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible
        };

        viewportImage.AddChild(viewport);
        ViewportResolution.FitWindow(viewport, logicalSize, widthFactor: frame.ViewportWidthFactor);
        viewportImage.Texture = viewport.GetTexture();
        viewportImage.VisibilityChanged += RefreshViewportUpdateMode;
        viewport.SizeChanged += FitProjection;
        parent.Resized += FitProjection;
        FitProjection();

        return viewport;

        void FitProjection()
        {
            // The render target rounds to whole pixels. Keep its projected center and horizontal scale exact.
            float width = viewport.Size.Aspect() * parent.Size.Y / frame.ViewportWidthFactor;
            float margin = (parent.Size.X - width) / 2;
            viewportImage.OffsetLeft = margin;
            viewportImage.OffsetRight = -margin;
        }

        void RefreshViewportUpdateMode()
        {
            // WhenVisible waits until the texture has been sampled, leaving the first room frame undrawn.
            viewport.RenderTargetUpdateMode = viewportImage.IsVisibleInTree() ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.WhenVisible;
        }
    }

    private static Camera3D MakeCamera(float[] cameraValues)
    {
        var frame = new RoomCameraFrame(cameraValues);

        var camera = new Camera3D
        {
            Name = "RoomCamera",
            Current = true,
            Near = RoomCameraNear,
            Far = RoomCameraFar,
            Fov = frame.Fov,
            KeepAspect = Camera3D.KeepAspectEnum.Height
        };

        camera.Transform = frame.Transform;

        return camera;
    }

    private static void FitHotspots(Control hotspots, RoomFrame frame)
    {
        hotspots.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        int count = hotspots.GetChildCount();

        for (var index = 0; index < count; index++)
        {
            TextureButton button = hotspots.GetChild<TextureButton>(index);
            Rect2 bounds = button.GetRect();
            hotspots.Resized += Place;
            Place();

            void Place()
            {
                // Keep cropped exits reachable on narrower displays without changing the artwork.
                Vector2 canvas = hotspots.Size;
                Rect2 fitted = frame.Fit(canvas);
                Vector2 stretch = fitted.Size / UiLayout.Frame;
                Vector2 position = fitted.Position + bounds.Position * stretch;
                Vector2 visibleSize = (bounds.Size * stretch).Min(canvas);
                button.Size = visibleSize;
                button.Position = (canvas / 2 + position).Clamp(Vector2.Zero, canvas - visibleSize);
            }
        }
    }

    private void AddDoor(Control parent, Door door, CampusIndicator hint, List<TextureButton> specialDoors)
    {
        var button = new TextureButton
        {
            Name = $"Door{door.Route.Destination}",
            Position = door.Bounds.Position,
            Size = door.Bounds.Size,
            IgnoreTextureSize = true
        };

        button.Pressed += EnterDoor;
        hint.Bind(button, CampusIndicator.RoomName(door.Route.Destination));

        if (door.Route.RequiresFollower)
            specialDoors.Add(button);

        parent.AddChild(button);

        void EnterDoor()
        {
            if (door.Route.RequiresFollower && HasFollower?.Invoke() != true)
                return;

            if (SelectClassmateUnderPointer(button))
                return;

            _clickedDoor = door;

            try
            {
                if (door.Route.RequiresFollower)
                    SpecialDoorSelected?.Invoke(door.Route.Destination);
                else
                    DoorSelected?.Invoke(door.Route.Destination);
            }
            finally
            {
                _clickedDoor = null;
            }
        }
    }

    private bool SelectClassmateUnderPointer(TextureButton button) => !button.HasFocus(true) && ClassmatePressed?.Invoke(GetLocalMousePosition()) == true;

    private void AddStatue(Control parent, Hotspot statue, CampusIndicator hint)
    {
        var button = new TextureButton
        {
            Name = "BuddhistStatue",
            Position = statue.Bounds.Position,
            Size = statue.Bounds.Size,
            IgnoreTextureSize = true
        };

        button.Pressed += VisitStatue;
        hint.Bind(button, Assets.Instance.Strings.Get("campus.statue", "Buddhist statue"));
        parent.AddChild(button);

        void VisitStatue()
        {
            if (!SelectClassmateUnderPointer(button))
                StatueSelected?.Invoke();
        }
    }

    private TextureButton AddClothes(Control parent, Clothes clothes, CampusIndicator hint)
    {
        var button = new TextureButton
        {
            Name = "ChangeClothes",
            Position = clothes.Bounds.Position,
            Size = clothes.Bounds.Size,
            IgnoreTextureSize = true
        };

        void OnPressed()
        {
            if (CanChangeClothes?.Invoke() != true)
                return;

            if (SelectClassmateUnderPointer(button))
                return;

            ClothesSelected?.Invoke();
        }

        button.Pressed += OnPressed;
        hint.Bind(button, Assets.Instance.Strings.Get("campus.changeClothes", "Change clothes"), CanChangeClothes);
        parent.AddChild(button);

        return button;
    }

    private void AddClubChange(Control parent, Hotspot clubChange, CampusIndicator hint)
    {
        var button = new TextureButton
        {
            Name = "ChangeClub",
            Position = clubChange.Bounds.Position,
            Size = clubChange.Bounds.Size,
            IgnoreTextureSize = true
        };

        button.Pressed += OnPressed;
        hint.Bind(button, Assets.Instance.Strings.Get("campus.changeClub", "Change club"), CanChangeClub);
        parent.AddChild(button);

        void OnPressed()
        {
            if (CanChangeClub?.Invoke() != true || SelectClassmateUnderPointer(button))
                return;

            hint.Hide();
            ClubChangeSelected?.Invoke();
        }
    }

    private readonly record struct RoomRead(Backdrop[] Layers, Room? Geometry, bool Navigation);

    private readonly record struct RoomFrame(Rect2 Source, float Width, Rect2? OverlaySource = null)
    {
        // Keep the vertical FOV and fit the horizontal projection independently of the background.
        internal float ViewportWidthFactor => UiLayout.Frame.Aspect() / Source.Size.Aspect();
        internal Vector2I PhotoSize => new(Mathf.RoundToInt(Width), FrameSize.Y);

        internal Rect2 Fit(Vector2 canvas)
        {
            UiLayout.ArtworkFit fit = UiLayout.FitRoom(canvas, Width);

            return new Rect2(Source.Position * fit.Zoom + fit.Offset, Source.Size * fit.Zoom);
        }
    }

    internal readonly record struct RoomArtKey(int RoomId, bool Evening);
    private sealed record LoadedBackdrop(Backdrop Definition, Texture2D Texture);
    private sealed record RoomArt(IReadOnlyList<LoadedBackdrop> Backdrops, Node3D? Geometry);

    internal sealed class PreparedRoomEntry(Control layers, Action attach) : IDisposable
    {
        private bool _attached;
        internal Control Layers => layers;

        public void Dispose()
        {
            if (!_attached)
                Layers.Free();
        }

        internal void Attach()
        {
            attach();
            _attached = true;
        }
    }

    internal sealed record PreparedRoomArt(RoomArtKey Key, IReadOnlyDictionary<string, Image?> Backdrops, XxModel? Model, CampusRoomNavigation? Navigation) : IDisposable
    {
        private Dictionary<int, CampusRoomNavigation>? _arrivalNavigation;
        private Dictionary<int, Room>? _roomDefinitions;

        public void Dispose()
        {
            DisposeBackdropImages(Backdrops.Values);
        }

        internal static PreparedRoomArt? ReadInitial(int roomId, bool evening, IReadOnlyList<int> arrivalRooms)
        {
            Dictionary<int, Room> rooms = ReadRooms();

            if (!rooms.TryGetValue(roomId, out Room? room))
                return null;

            PreparedRoomArt? prepared = ReadPreparedRoomArt(new RoomArtKey(roomId, evening), new RoomRead(room.Backdrops, room, true), []);

            if (prepared is null)
                return null;

            prepared._roomDefinitions = rooms;
            prepared._arrivalNavigation = [];

            foreach (int arrivalRoomId in arrivalRooms)
            {
                if (arrivalRoomId == roomId || !rooms.TryGetValue(arrivalRoomId, out Room? arrivalRoom))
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
            view.CampusRooms.InstallInitial(_roomDefinitions, _arrivalNavigation);
        }
    }
}