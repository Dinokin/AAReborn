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
    private const float HintScale = 0.5f;
    private const int RecentRoomLimit = 16;
    private readonly Dictionary<string, Texture2D?> _backdropTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RoomArtKey> _recentRooms = new(RecentRoomLimit);
    private readonly HashSet<Texture2D> _retainedBackdrops = [];
    private readonly Dictionary<RoomArtKey, RoomArt> _roomArt = [];
    private bool _artChanged;
    private Camera3D? _camera;
    private Door? _clickedDoor;
    private TextureButton? _clothesButton;
    private Control? _layers;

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
        if (_layers is null)
            return;

        foreach (TextureButton button in _layers.GetChildren().OfType<TextureButton>())
            button.Visible = visible;

        if (!visible)
            _layers.GetNode<TextureRect>("DoorHint").Hide();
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

        return renderRect.HasPoint(projected) ? (projected - renderRect.Position) / renderRect.Size * displaySize : null;
    }

    internal CampusPointerRay? PointerRay(Vector2 position)
    {
        if (_camera is null || Size.X <= 0 || Size.Y <= 0)
            return null;

        Vector2 normalized = position / Size * 2 - Vector2.One;
        float halfVerticalFovRadians = Mathf.DegToRad(_camera.Fov) * 0.5f;
        float tangent = Mathf.Tan(halfVerticalFovRadians);
        float cameraRayX = normalized.X * tangent * FrameSize.X / FrameSize.Y;
        float cameraRayY = -normalized.Y * tangent;
        var direction = new Vector3(cameraRayX, cameraRayY, -1);
        Vector3 origin = _camera.Transform.Origin;
        Vector3 ray = (_camera.Transform.Basis * direction).Normalized();

        return new CampusPointerRay(origin, ray);
    }

    internal IReadOnlyList<Vector3> PathToClassmate(Vector3 start, Vector3 destination) => Routes.PathToClassmate(PresentedRoom, start, destination);

    internal IReadOnlyList<Vector3> PathIntoView(Vector3 start)
    {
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
            Vector2 screen = RoomCameraFrame.Project(camera.Transform, camera.Fov, position);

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

        var cachedBackdrops = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        foreach (Backdrop backdrop in room.Backdrops)
        {
            CaptureBackdrop(backdrop.File);

            if (evening)
                CaptureBackdrop("U_" + backdrop.File);
        }

        bool readNavigation = !CampusRooms.HasNavigation(roomId);

        return () => ReadPreparedRoomArt(key, room, cachedBackdrops, readNavigation);

        void CaptureBackdrop(string file)
        {
            if (_backdropTextures.TryGetValue($"{Artwork}/{file}", out Texture2D? texture))
                cachedBackdrops[file] = texture is not null;
        }
    }

    private static PreparedRoomArt? ReadPreparedRoomArt(RoomArtKey key, Room room, Dictionary<string, bool> cachedBackdrops, bool readNavigation)
    {
        var images = new Dictionary<string, Image?>(StringComparer.OrdinalIgnoreCase);
        PreparedRoomArt? prepared = null;

        try
        {
            foreach (Backdrop backdrop in room.Backdrops)
            {
                if (key.Evening && ReadBackdrop("U_" + backdrop.File))
                    continue;

                if (!ReadBackdrop(backdrop.File) && backdrop.Mode == BackdropMode.Base)
                    return prepared = new PreparedRoomArt(key, images, null, null);
            }

            XxModel? model = ReadRoomModel(room, key.Evening);
            CampusRoomNavigation? navigation = readNavigation ? ReadNavigation(room) : null;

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
            RoomArtKey key = prepared.Key;

            if (_roomArt.ContainsKey(key))
                return;

            try
            {
                foreach ((string file, Image? image) in prepared.Backdrops)
                {
                    var textureKey = $"{Artwork}/{file}";

                    if (_backdropTextures.ContainsKey(textureKey))
                        continue;

                    ImageTexture? texture = image is null ? null : ImageTexture.CreateFromImage(image);

                    if (texture is not null)
                        texture.ResourceName = file;

                    _backdropTextures.Add(textureKey, texture);
                }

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

        var layers = new Control { MouseFilter = MouseFilterEnum.Ignore };

        try
        {
            RoomArt? art = LoadRoomArt(new RoomArtKey(roomId, evening), room);

            if (art is null)
            {
                layers.Free();

                return null;
            }

            foreach ((Backdrop backdrop, Texture2D texture) in art.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground)
                    continue;

                TextureRect image = AddBackdrop(layers, backdrop, texture);

                if (backdrop.Mode == BackdropMode.Additive)
                    image.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
            }

            var hint = new TextureRect { Name = "DoorHint", Visible = false, MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
            SubViewport viewport = AddViewport(layers);
            Camera3D camera = MakeCamera(room.Camera);
            viewport.AddChild(camera);

            if (art.Geometry is { } geometry)
                viewport.AddChild(geometry.Duplicate());

            var actorRoot = new Node3D { Name = "Actors" };
            viewport.AddChild(actorRoot);

            if (CampusRooms.ArrivalSpawn(roomId, PresentedRoom, SpawnTransform, crossing) is not { } spawn)
            {
                layers.Free();

                return null;
            }

            foreach ((Backdrop backdrop, Texture2D texture) in art.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground)
                    AddBackdrop(layers, backdrop, texture);
            }

            var specialDoors = new List<(TextureButton Button, TextureRect Hint)>();

            foreach (Door door in room.Doors)
            {
                if (door.Route.RequiresFollower || CanShowRoom(door.Route.Destination))
                    AddDoor(layers, door, hint, specialDoors);
            }

            if (room.Statue is { } statue)
                AddStatue(layers, statue, hint);

            TextureButton? clothesButton = room.Clothes is { } clothes ? AddClothes(layers, clothes, hint) : null;

            if (room.ClubChange is { } clubChange)
                AddClubChange(layers, clubChange, hint);

            layers.AddChild(hint);

            return new PreparedRoomEntry(layers, Attach);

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

            if (backdrop.Mode == BackdropMode.Additive && backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
                additive = texture;
        }

        Node3D? geometry = null;
        XxModel? model = prepared is null ? ReadRoomModel(room, key.Evening) : prepared.Model;

        if (model is not null)
            geometry = new CampusRoomGeometry(model, additive).Build();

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

    internal Control CreateEncounterBackdrop(int roomId, bool evening, bool includeStaticGeometry = false)
    {
        var layers = new Control { Name = "CampusBackdrop", MouseFilter = MouseFilterEnum.Ignore };

        if (!Rooms.TryGetValue(roomId, out Room? room))
        {
            AddPrivateBackdrop(layers, roomId, evening);

            return layers;
        }

        foreach (Backdrop backdrop in room.Backdrops.Where(layer => layer.Mode != BackdropMode.Foreground))
        {
            if (LoadBackdrop(backdrop.File, evening) is not { } texture)
                continue;

            TextureRect image = AddBackdrop(layers, backdrop, texture);

            if (backdrop.Mode == BackdropMode.Additive)
                image.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        }

        // 4F1850 retains the live ordinary-room pass behind the scene. Sharing
        // its viewport texture keeps moving background actors live; duplicating
        // their current meshes here freezes both movement and animation.
        if (roomId == PresentedRoom && _layers?.GetNodeOrNull<TextureRect>("RoomGeometry") is { Texture: { } liveRoom })
        {
            var background = new TextureRect { Name = "LiveRoomGeometry", Texture = liveRoom, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore };
            layers.AddChild(background);
            background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }
        else if (includeStaticGeometry && room.Model.Length > 0 && LoadRoomArt(new RoomArtKey(roomId, evening), room)?.Geometry is { } geometry)
        {
            SubViewport viewport = AddViewport(layers);
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
            viewport.AddChild(MakeCamera(room.Camera));
            viewport.AddChild(geometry.Duplicate());
        }

        foreach (Backdrop backdrop in room.Backdrops.Where(layer => layer.Mode == BackdropMode.Foreground))
        {
            if (LoadBackdrop(backdrop.File, evening) is { } texture)
                AddBackdrop(layers, backdrop, texture);
        }

        return layers;
    }

    private static TextureRect AddBackdrop(Control parent, Backdrop backdrop, Texture2D texture)
    {
        var image = new TextureRect { Name = Path.GetFileNameWithoutExtension(backdrop.File), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, Texture = texture, Position = backdrop.Bounds.Position, Size = backdrop.Bounds.Size, MouseFilter = MouseFilterEnum.Ignore };
        parent.AddChild(image);

        return image;
    }

    private static SubViewport AddViewport(Control parent)
    {
        var viewportImage = new TextureRect { Name = "RoomGeometry", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore };
        parent.AddChild(viewportImage);
        viewportImage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var viewport = new SubViewport { Size = FrameSize, OwnWorld3D = true, TransparentBg = true, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible };
        viewportImage.AddChild(viewport);
        ViewportResolution.FitWindow(viewport, FrameSize);
        viewportImage.Texture = viewport.GetTexture();
        viewportImage.VisibilityChanged += RefreshViewportUpdateMode;

        return viewport;

        void RefreshViewportUpdateMode()
        {
            // WhenVisible waits until the texture has been sampled, leaving the first room frame undrawn.
            viewport.RenderTargetUpdateMode = viewportImage.IsVisibleInTree() ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.WhenVisible;
        }
    }

    private static Camera3D MakeCamera(float[] cameraValues)
    {
        var frame = new RoomCameraFrame(cameraValues);
        var camera = new Camera3D { Name = "RoomCamera", Current = true, Near = RoomCameraNear, Far = RoomCameraFar, Fov = frame.Fov, KeepAspect = Camera3D.KeepAspectEnum.Height };
        camera.Transform = frame.Transform;

        return camera;
    }

    private void AddDoor(Control parent, Door door, TextureRect hint, List<(TextureButton Button, TextureRect Hint)> specialDoors)
    {
        var button = new TextureButton { Name = $"Door{door.Route.Destination}", Position = door.Bounds.Position, Size = door.Bounds.Size, IgnoreTextureSize = true, FocusMode = FocusModeEnum.None };

        button.Pressed += () =>
        {
            if (door.Route.RequiresFollower && HasFollower?.Invoke() != true)
                return;

            Func<Vector2, bool>? classmateHandler = ClassmatePressed;
            var classmatePressed = false;

            if (classmateHandler is not null)
            {
                Vector2 position = GetLocalMousePosition();
                classmatePressed = classmateHandler(position);
            }

            if (classmatePressed)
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
        };

        button.MouseEntered += () =>
        {
            if (door.HintPosition is not { } position || (door.Route.RequiresFollower && HasFollower?.Invoke() != true))
                return;

            FormattableString hintName = $"mpsp_00_00_{door.Route.Destination:D2}.tga";
            string file = FormattableString.Invariant(hintName);
            hint.Texture = Assets.Instance.Texture(file);
            hint.Position = position;

            if (hint.Texture is { } texture)
                hint.Size = texture.GetSize() * HintScale;

            hint.Visible = hint.Texture is not null;
        };

        button.MouseExited += hint.Hide;

        if (door.Route.RequiresFollower)
            specialDoors.Add((button, hint));

        parent.AddChild(button);
    }

    private void AddStatue(Control parent, Hotspot statue, TextureRect hint)
    {
        var button = new TextureButton { Name = "BuddhistStatue", AccessibilityName = "Buddhist statue", Position = statue.Bounds.Position, Size = statue.Bounds.Size, IgnoreTextureSize = true, FocusMode = FocusModeEnum.None };

        button.Pressed += () =>
        {
            Func<Vector2, bool>? classmateHandler = ClassmatePressed;
            var classmatePressed = false;

            if (classmateHandler is not null)
            {
                Vector2 position = GetLocalMousePosition();
                classmatePressed = classmateHandler(position);
            }

            if (!classmatePressed)
                StatueSelected?.Invoke();
        };

        button.MouseEntered += () => ShowHotspotHint(hint, "mpsp_01_00_00.tga", statue.HintPosition, HintScale);
        button.MouseExited += hint.Hide;
        parent.AddChild(button);
    }

    private TextureButton AddClothes(Control parent, Clothes clothes, TextureRect hint)
    {
        var button = new TextureButton { Name = "ChangeClothes", AccessibilityName = "Change clothes", Position = clothes.Bounds.Position, Size = clothes.Bounds.Size, IgnoreTextureSize = true, FocusMode = FocusModeEnum.None };

        void OnPressed()
        {
            if (CanChangeClothes?.Invoke() != true)
                return;

            Vector2 mousePosition = GetLocalMousePosition();

            if (ClassmatePressed?.Invoke(mousePosition) == true)
                return;

            ClothesSelected?.Invoke();
        }

        void OnMouseEntered()
        {
            if (CanChangeClothes?.Invoke() != true)
                return;

            //561480 uses the changing-room action hint, separate from room labels.
            FormattableString hintName = $"mpsp_02_00_{clothes.Gender:00}.tga";
            string file = FormattableString.Invariant(hintName);
            hint.Texture = Assets.Instance.Texture(file);
            hint.Position = clothes.HintPosition;

            if (hint.Texture is { } texture)
                hint.Size = texture.GetSize() * HintScale;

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
        var button = new TextureButton { Name = "ChangeClub", AccessibilityName = "Change club", Position = clubChange.Bounds.Position, Size = clubChange.Bounds.Size, IgnoreTextureSize = true, FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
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

            PreparedRoomArt? prepared = ReadPreparedRoomArt(new RoomArtKey(roomId, evening), room, [], true);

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