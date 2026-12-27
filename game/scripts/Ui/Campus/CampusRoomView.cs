using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering;
using AAReborn.Settings;
using Godot;
using Godot.Collections;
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

    private static readonly CanvasItemMaterial RoomComposite = new()
    {
        BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha
    };

    private readonly System.Collections.Generic.Dictionary<string, Texture2D?> _backdropTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RoomArtKey> _recentRooms = new(RecentRoomLimit);
    private readonly HashSet<Texture2D> _retainedBackdrops = [];
    private readonly System.Collections.Generic.Dictionary<RoomArtKey, RoomArt> _roomArt = [];
    private readonly List<TextureRect> _roomImages = [];
    private SubViewport? _actorViewport;
    private bool _artChanged;
    private RoomFrame _artworkFrame = OriginalFrame;
    private Camera3D? _camera;
    private CharacterLightingBinding? _campusLighting;
    private CharacterDrawOrder? _characterOrder;
    private Door? _clickedDoor;
    private TextureButton? _clothesButton;
    private bool _hasRoomGeometry;
    private Control? _layers;
    private bool _lightingEvening;
    private int _lightingRoom;
    private bool _priorDebanding;
    private bool _roomDrawPending;
    private float _roomFov;
    private Node3D? _scenery;

    internal int PresentedRoom { get; private set; } = -1;
    internal bool PresentedEvening { get; private set; }

    internal CharacterLightingBinding CampusLighting
    {
        get
        {
            if (_campusLighting is null || _lightingRoom != PresentedRoom || _lightingEvening != PresentedEvening)
            {
                XlModel profile = _campusLighting is not null && _lightingEvening == PresentedEvening ? _campusLighting.Actor.Profile : CharacterLightingState.ReadProfile(CharacterLightingState.ConversationProfile(PresentedEvening));

                // Conversation lights face the default camera. Keep that angle for each fixed room camera.
                var lighting = new CharacterLightingState(profile, _camera?.Basis);
                _campusLighting = new CharacterLightingBinding(lighting, lighting);
                _lightingRoom = PresentedRoom;
                _lightingEvening = PresentedEvening;
            }

            return _campusLighting;
        }
    }

    internal Node3D? ActorRoot { get; private set; }

    internal Transform3D SpawnTransform { get; private set; } = Transform3D.Identity;

    internal IReadOnlyList<Vector3> ArrivalPath { get; private set; } = [];

    internal Func<bool>? HasFollower { get; set; }

    internal Func<bool>? CanChangeClothes { get; set; }

    internal Func<bool>? CanChangeClub { get; set; }

    internal Func<Vector2, bool>? ClassmatePressed { get; set; }
    internal Action<InputEvent>? TouchInput { get; set; }
    internal List<TouchDoor>? TouchDoors { get; private set; }

    private System.Collections.Generic.Dictionary<int, Room> Rooms => CampusRooms.Rooms;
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
        if (TouchInput is not null && input is InputEventScreenTouch or InputEventScreenDrag)
        {
            TouchInput(input);
            AcceptEvent();

            return;
        }

        if (TouchInput is not null && input.Device == InputEvent.DeviceIdEmulation)
            return;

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

    internal ProjectionPass BeginProjection(Vector2 displaySize) => new(_camera, displaySize, _artworkFrame.ProjectionScale);

    internal CampusPointerRay? PointerRay(Vector2 position, bool requireInside = false)
    {
        if (_camera is null)
            return null;

        Vector2 canvas = Size;

        if (canvas.X <= 0 || canvas.Y <= 0 || (requireInside && !new Rect2(Vector2.Zero, canvas).HasPoint(position)))
            return null;

        Rect2 frame = _artworkFrame.Fit(canvas);
        Vector2 normalized = (position * 2 - canvas - frame.GetCenter() * 2) / frame.Size.Y;
        float halfVerticalFovRadians = Mathf.DegToRad(_roomFov) * 0.5f;
        float tangent = Mathf.Tan(halfVerticalFovRadians);
        float cameraRayX = normalized.X * tangent * _artworkFrame.ViewportWidthFactor;
        float cameraRayY = -normalized.Y * tangent;
        var direction = new Vector3(cameraRayX, cameraRayY, -1);
        Transform3D camera = _camera.Transform;

        return new CampusPointerRay(camera.Origin, (camera.Basis * direction).Normalized());
    }

    internal IReadOnlyList<Vector3> PathToClassmate(Vector3 start, Vector3 destination) => Routes.PathToClassmate(PresentedRoom, start, destination);

    internal IReadOnlyList<Vector3> PathIntoView(Vector3 start)
    {
        if (_camera is null)
            return [];

        Transform3D camera = _camera.Transform;
        Vector2 canvas = Size;
        Rect2 frame = _artworkFrame.Fit(canvas);

        if (IsInView(start) || CampusRooms.Navigation(PresentedRoom) is not { } navigation)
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
            Vector2 screen = RoomCameraFrame.Project(camera, _roomFov, position);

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

        System.Collections.Generic.Dictionary<string, RoomFrame?> cachedBackdrops = CachedBackdrops(room.Backdrops, evening);
        bool readNavigation = !CampusRooms.HasNavigation(roomId);

        var request = new RoomRead(room.Backdrops, room, readNavigation, GameSettings.Instance.HighPolyCampus);

        return () => ReadPreparedRoomArt(key, request, cachedBackdrops);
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

        System.Collections.Generic.Dictionary<string, RoomFrame?> cached = CachedBackdrops(layers, evening);

        foreach (Backdrop layer in layers)
        {
            if (evening && cached.GetValueOrDefault("U_" + layer.File) is not null)
                continue;

            if (!cached.ContainsKey(layer.File) || (evening && !cached.ContainsKey("U_" + layer.File)))
                return Assets.Instance.PrepareInBackground(ReadLayers, cancellation);
        }

        return null;

        PreparedRoomArt? ReadLayers(CancellationToken stop) => ReadPreparedRoomArt(new RoomArtKey(roomId, evening), new RoomRead(layers, null, false), cached, stop);
    }

    private System.Collections.Generic.Dictionary<string, RoomFrame?> CachedBackdrops(Backdrop[] layers, bool evening)
    {
        // A worker can outlive the live texture cache. Snapshot only the projection and availability.
        var cachedBackdrops = new System.Collections.Generic.Dictionary<string, RoomFrame?>(StringComparer.OrdinalIgnoreCase);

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
                cachedBackdrops[file] = texture is null ? null : ArtworkFrame(texture);
        }
    }

    private static PreparedRoomArt? ReadPreparedRoomArt(RoomArtKey key, RoomRead request, System.Collections.Generic.Dictionary<string, RoomFrame?> cachedBackdrops, CancellationToken cancellation = default)
    {
        var prepared = new PreparedRoomArt(key);

        try
        {
            foreach (Backdrop backdrop in request.Layers)
            {
                cancellation.ThrowIfCancellationRequested();
                RoomFrame? projection = key.Evening ? ReadBackdrop("U_" + backdrop.File) : null;
                projection ??= ReadBackdrop(backdrop.File);

                if (projection is null)
                {
                    if (backdrop.Mode == BackdropMode.Base)
                        return prepared;

                    continue;
                }

                if (request.Geometry is null || backdrop.Bounds != new Rect2(Vector2.Zero, FrameSize))
                    continue;

                if (backdrop.Mode == BackdropMode.Base)
                    prepared.Frame = projection.Value;
                else if (backdrop.Mode == BackdropMode.Additive)
                    prepared.AdditiveMaterials ??= [];
            }

            if (request.Geometry is { } room)
            {
                prepared.Navigation = request.Navigation ? ReadNavigation(room) : null;

                if (ReadRoomModel(room, key.Evening) is { } modelBytes)
                    prepared.Geometry = prepared.Frame.BuildGeometry(modelBytes, null, prepared.AdditiveMaterials, request.PrepareCollisions);
            }

            return prepared;
        }
        catch (Exception error) when (IsRoomAssetError(error) || error is UnauthorizedAccessException)
        {
            // A direct room load still handles failed assets and reports their errors.
            prepared.Dispose();

            return null;
        }
        catch
        {
            prepared.Dispose();

            throw;
        }

        RoomFrame? ReadBackdrop(string file)
        {
            if (cachedBackdrops.TryGetValue(file, out RoomFrame? cached))
                return cached;

            if (!prepared.Backdrops.TryGetValue(file, out Resource? resource))
            {
                if (request.Geometry is not null)
                {
                    resource = Assets.Instance.ReadTexture(Artwork, file);
                }
                else
                {
                    // Encounter tasks have no render-thread pump at shutdown. Leave GPU resources to the room view.
                    if (Assets.FindBuiltInBackground(file) is not null)
                        return OriginalFrame;

                    resource = Assets.DecodeTextureImage(Assets.Instance.ReadSharedMember(Artwork, file), file);
                }

                prepared.Backdrops.Add(file, resource);
            }

            if (resource is null)
                return null;

            return resource is Texture2D texture ? ArtworkFrame(texture) : OriginalFrame;
        }
    }

    internal void CacheBackdropImages(PreparedRoomArt prepared)
    {
        foreach ((string file, Resource? resource) in prepared.Backdrops)
        {
            var textureKey = $"{Artwork}/{file}";

            if (_backdropTextures.ContainsKey(textureKey))
                continue;

            if (resource is Texture2D texture)
            {
                _backdropTextures.Add(textureKey, texture);
                prepared.Backdrops.Remove(file);
            }
            else
            {
                _backdropTextures.Add(textureKey, resource is Image image ? Assets.CreateTexture(image, file) : null);
            }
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
        ClearRoomArt();
        CampusRooms.ClearNavigation();
    }

    internal void ClearRoomArt()
    {
        foreach (RoomArt art in _roomArt.Values)
            art.Geometry?.Free();

        _roomArt.Clear();
        _recentRooms.Clear();

        foreach (Texture2D? texture in _backdropTextures.Values)
            texture?.Dispose();

        _backdropTextures.Clear();
    }

    internal void ApplyCampusShadows()
    {
        if (_camera is null || _characterOrder?.DirectionalShadowLight is not { } light)
            return;

        Transform3D? direction = CharacterShadows.DirectionalTransform(CampusLighting.ShadowSource.ShadowDirection);
        light.ShadowEnabled = direction.HasValue && GameSettings.ShadowsEnabled;

        if (direction is { } transform)
            light.Transform = transform;

        if (!light.ShadowEnabled)
            return;

        // The fixed room camera can be hundreds of units from the actors. Keep the fade beyond the walkable area.
        Transform3D camera = _camera.Transform;
        Vector3 forward = -camera.Basis.Z;
        float depth = forward.Dot(SpawnTransform.Origin - camera.Origin);

        if (CampusRooms.Navigation(PresentedRoom) is { } navigation)
            foreach (ref readonly CampusRoomAnchor anchor in navigation.WanderAnchors)
                depth = MathF.Max(depth, forward.Dot(anchor.Pose.Origin - camera.Origin));

        light.DirectionalShadowMaxDistance = MathF.Max(CharacterShadows.MaximumShadowDistance, depth / light.DirectionalShadowFadeStart);
    }

    internal void ApplyCampusModels()
    {
        if (_camera is null)
            return;

        if (GameSettings.Instance.HighPolyCampus)
        {
            if (_camera.Environment is not null)
                return;

            if (_characterOrder is null)
            {
                _priorDebanding = _actorViewport!.UseDebanding;
                // Shadow receivers get their entire toon color from the directional light pass.
                DirectionalLight3D light = CharacterShadows.CreateLight();

                _characterOrder = new CharacterDrawOrder
                {
                    DirectionalShadowLight = light
                };

                _characterOrder.AddChild(light);
                _actorViewport.AddChild(_characterOrder);
            }

            ApplyCampusShadows();
            _camera.Environment = CharacterDrawOrder.CreateDisplayEnvironment();
            SetRoomDisplayRgb(true);
        }
        else if (_characterOrder is not null)
        {
            _characterOrder.QueueFree();
            _characterOrder = null;
            _camera.Environment = null;
            _actorViewport!.UseDebanding = _priorDebanding;
            SetRoomDisplayRgb(false);
        }
    }

    private void SetRoomDisplayRgb(bool enabled)
    {
        if (_hasRoomGeometry)
            // Room snapshots share the materials but use the normal linear pipeline.
            foreach (Node mesh in _scenery!.FindChildren("*", nameof(MeshInstance3D), owned: false))
                ((MeshInstance3D)mesh).SetInstanceShaderParameter(CampusRoomGeometry.DisplayRgb, enabled);

        QueueRoomDraw();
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

            TextureRect image = AddViewportImage(layers, frame);
            var scenery = new Node3D();
            image.AddChild(scenery);
            Camera3D camera = MakeCamera(room.Camera);
            float roomFov = camera.Fov;
            scenery.AddChild(camera);
            FitCamera(layers, camera, frame);

            if (art.Geometry is { } geometry)
                scenery.AddChild(geometry.Duplicate());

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
            List<TouchDoor>? touchDoors = TouchInput is null ? null : new List<TouchDoor>(room.Doors.Length);

            foreach (Door door in room.Doors)
            {
                if (!door.Route.RequiresFollower && !CanShowRoom(door.Route.Destination))
                    continue;

                TextureButton button = AddDoor(hotspots, door, hint, specialDoors);
                touchDoors?.Add(new TouchDoor(button, door));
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
                TouchDoors = touchDoors;
                _specialDoorButtons.AddRange(specialDoors);
                SetProcess(_specialDoorButtons.Count != 0);
                _doorsAvailable = null;
                _clothesButton = clothesButton;
                RefreshSpecialDoors();
                RefreshClothesControl();
                _layers?.Hide();
                _layers?.QueueFree();
                PrepareActorViewport(frame);
                image.RemoveChild(scenery);
                _actorViewport!.AddChild(scenery);
                _scenery = scenery;
                _hasRoomGeometry = art.Geometry is not null;
                BindRoomImage(image);
                layers.Resized += QueueRoomDraw;
                AddChild(layers);
                layers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                _layers = layers;
                _camera = camera;
                _roomFov = roomFov;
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
                SpawnTransform = spawn;
                ApplyCampusModels();
                ArrivalPath = [];
            }
        }
        catch (Exception error) when (IsRoomAssetError(error))
        {
            layers.Free();
            var roomLoadFailureMessage = $"Could not load AA2 room {roomId}. {error.Message}";
            Assets.Log?.Warn(roomLoadFailureMessage);

            return null;
        }
    }

    private RoomArt? LoadRoomArt(RoomArtKey key, Room room, PreparedRoomArt? prepared = null)
    {
        if (_roomArt.TryGetValue(key, out RoomArt? art))
            return art;

        var backdrops = new List<LoadedBackdrop>(room.Backdrops.Length);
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

        if (prepared is not null)
        {
            if (prepared.Frame != frame || prepared.AdditiveMaterials is not null != additive is not null)
                return null;

            if (prepared.AdditiveMaterials is { } materials)
                foreach (ShaderMaterial material in materials)
                    material.SetShaderParameter("light_overlay", additive!);

            geometry = prepared.Geometry;
            prepared.Geometry = null;
        }
        else if (ReadRoomModel(room, key.Evening) is { } modelBytes)
        {
            geometry = frame.BuildGeometry(modelBytes, additive);
        }

        art = new RoomArt(backdrops, geometry);
        _roomArt.Add(key, art);
        _artChanged = true;

        return art;
    }

    private static byte[]? ReadRoomModel(Room room, bool evening)
    {
        if (room.Model.Length == 0)
            return null;

        Assets assets = Assets.Instance;

        if (evening && assets.ReadSharedMember(Artwork, "U_" + room.Model, true) is { } alternate)
            return alternate;

        return assets.ReadSharedMember(Artwork, room.Model);
    }

    private static bool IsRoomAssetError(Exception error) => error is IOException or ArgumentException or InvalidDataException or NotSupportedException;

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
        if (roomId == PresentedRoom && _scenery is not null)
        {
            BindRoomImage(AddViewportImage(layers, _artworkFrame, "LiveRoomGeometry"));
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

    private static Rect2 BundledProjection(ReadOnlySpan<char> backgroundId)
    {
        if (backgroundId.StartsWith("U_"))
            backgroundId = backgroundId[2..];

        // Camera bounds in bundled pixels, weighted toward landmarks near walking anchors and shared across lighting variants.
        return backgroundId switch
        {
            "MP00_00" => new Rect2(320, -2.4f, 2421.4f, 1332.6f),
            "MP01_00" => new Rect2(354, 0, 2384, 1328),
            "MP02_00" => new Rect2(298.8f, -0.3f, 2403.7f, 1336.2f),
            "MP03_00" => new Rect2(383, 91, 2315, 1233),
            "MP04_00" => new Rect2(175.5f, 2.3f, 2433, 1348.2f),
            "MP05_00" => new Rect2(328.9f, -0.6f, 2338.4f, 1341.7f),
            "MP06_00" => new Rect2(335.9f, 0.7f, 2387.7f, 1343.8f),
            "MP08_00" => new Rect2(328.5f, -0.9f, 2442.1f, 1349),
            "MP09_00" => new Rect2(407, 80.6f, 2257.3f, 1255.1f),
            "MP10_00" => new Rect2(360.3f, 6.2f, 2447.1f, 1340.7f),
            "MP11_00" => new Rect2(363, -0.3f, 2401.7f, 1340.7f),
            "MP13_00" => new Rect2(266.1f, -5.9f, 2450, 1353.2f),
            "MP15_00" => new Rect2(292.9f, 7.9f, 2439.4f, 1339.8f),
            "MP16_00" => new Rect2(322.3f, 21.7f, 2382.2f, 1313),
            "MP21_00" => new Rect2(286, -6.4f, 2401.6f, 1345.8f),
            "MP23_00" => new Rect2(353.5f, 0.4f, 2362.9f, 1339.4f),
            "MP27_00" => new Rect2(286.9f, -1.6f, 2420.2f, 1348.8f),
            "MP28_00" => new Rect2(161.6f, 7, 2445.6f, 1346.5f),
            "MP30_00" => new Rect2(274.7f, -12.1f, 2346.5f, 1350.9f),
            "MP32_00" => new Rect2(290.7f, 13.2f, 2486, 1350.8f),
            "MP38_00" => new Rect2(372.9f, 0, 2355.8f, 1347.5f),
            "MP39_00" => new Rect2(383.4f, 13.7f, 2402.6f, 1334.6f),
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

            float height = unitsPerPixel * layers.Size.Y * frame.ProjectionScale.Y;

            if (offset == Vector2.Zero)
                camera.SetPerspective(Mathf.RadToDeg(2 * Mathf.Atan(height / (2 * camera.Near))), camera.Near, camera.Far);
            else
                camera.SetFrustum(height, offset, camera.Near, camera.Far);
        }
    }

    private void PrepareActorViewport(RoomFrame frame)
    {
        // Keep the actor tree alive across room switches. Leaving the tree destroys the native simulations.
        _artworkFrame = frame;

        if (_actorViewport is null)
        {
            _actorViewport = CreateViewport();
            AddChild(_actorViewport);
            ViewportResolution.FitWindow(_actorViewport, null);
            _actorViewport.SizeChanged += QueueRoomDraw;

            ActorRoot = new Node3D
            {
                Name = "Actors"
            };

            _actorViewport.AddChild(ActorRoot);
            ActorRoot.ChildEnteredTree += ActorEntered;
            ActorRoot.ChildExitingTree += ActorExiting;

            return;
        }

        if (_scenery is not null)
        {
            _actorViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            _actorViewport.RemoveChild(_scenery);
            _scenery.QueueFree();
            _scenery = null;
        }

        ActorRoot!.Show();
        ActorRoot.ProcessMode = ProcessModeEnum.Inherit;
    }

    private void BindRoomImage(TextureRect image)
    {
        image.TreeEntered += Attach;
        image.TreeExiting += Detach;
        image.VisibilityChanged += QueueRoomDraw;

        void Attach()
        {
            _roomImages.Add(image);
            QueueRoomDraw();
        }

        void Detach()
        {
            _roomImages.Remove(image);
            QueueRoomDraw();
        }
    }

    private void ActorEntered(Node actor)
    {
        ((Node3D)actor).VisibilityChanged += QueueRoomDraw;
        QueueRoomDraw();
    }

    private void ActorExiting(Node actor)
    {
        ((Node3D)actor).VisibilityChanged -= QueueRoomDraw;
        QueueRoomDraw();
    }

    internal void QueueRoomDraw()
    {
        if (_roomDrawPending)
            return;

        _roomDrawPending = true;
        CallDeferred(MethodName.RefreshRoomDraw);
    }

    private void RefreshRoomDraw()
    {
        _roomDrawPending = false;

        if (_actorViewport is null || _scenery is null || !IsInsideTree())
            return;

        bool live = HasVisibleActors();
        Texture2D? texture = live || _hasRoomGeometry ? _actorViewport.GetTexture() : null;
        SubViewport.UpdateMode mode = live ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.Once;
        var visible = false;

        foreach (TextureRect image in _roomImages)
        {
            image.Texture = texture;
            visible |= image.IsVisibleInTree();

            // Encounters composite these layers into a separate 2D background texture.
            if (image.GetViewport() is SubViewport { Disable3D: true } backdrop)
                backdrop.RenderTargetUpdateMode = mode;
        }

        if (texture is null || !visible)
        {
            // Hidden actors can still need a one-shot draw during model preparation.
            if (_actorViewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Once)
                _actorViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;

            return;
        }

        _actorViewport.RenderTargetUpdateMode = mode;
    }

    private bool HasVisibleActors()
    {
        for (int index = 0, count = ActorRoot!.GetChildCount(); index < count; index++)
        {
            if (ActorRoot.GetChild<Node3D>(index).IsVisibleInTree())
                return true;
        }

        return false;
    }

    private static SubViewport AddViewport(Control parent, RoomFrame frame, Vector2I logicalSize)
    {
        TextureRect image = AddViewportImage(parent, frame);
        SubViewport viewport = CreateViewport();
        image.AddChild(viewport);
        ViewportResolution.FitWindow(viewport, logicalSize);
        BindViewport(image, viewport);

        return viewport;
    }

    private static TextureRect AddViewportImage(Control parent, RoomFrame frame, string name = "RoomGeometry")
    {
        Vector2 margin = (Vector2.One - frame.ProjectionScale) / 2;

        var viewportImage = new TextureRect
        {
            Name = name,
            Material = RoomComposite,
            AnchorLeft = margin.X,
            AnchorRight = 1 - margin.X,
            AnchorTop = margin.Y,
            AnchorBottom = 1 - margin.Y,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore
        };

        parent.AddChild(viewportImage);

        return viewportImage;
    }

    private static SubViewport CreateViewport() => new()
    {
        Size = FrameSize,
        OwnWorld3D = true,
        TransparentBg = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible
    };

    private static void BindViewport(TextureRect viewportImage, SubViewport viewport)
    {
        viewportImage.Texture = viewport.GetTexture();
        viewportImage.VisibilityChanged += RefreshViewportUpdateMode;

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

        if (count == 0)
            return;

        var buttons = new HotspotBounds[count];

        for (var index = 0; index < count; index++)
        {
            TextureButton button = hotspots.GetChild<TextureButton>(index);
            buttons[index] = new HotspotBounds(button, button.GetRect());
        }

        hotspots.Resized += Place;
        Place();

        void Place()
        {
            // Keep cropped exits reachable on narrower displays without changing the artwork.
            Vector2 canvas = hotspots.Size;
            Rect2 fitted = frame.Fit(canvas);
            Vector2 stretch = fitted.Size / UiLayout.Frame;

            foreach (HotspotBounds hotspot in buttons)
            {
                Rect2 bounds = hotspot.Bounds;
                Vector2 position = fitted.Position + bounds.Position * stretch;
                Vector2 visibleSize = (bounds.Size * stretch).Min(canvas);
                hotspot.Button.Size = visibleSize;
                hotspot.Button.Position = (canvas / 2 + position).Clamp(Vector2.Zero, canvas - visibleSize);
            }
        }
    }

    private TextureButton AddDoor(Control parent, Door door, CampusIndicator hint, List<TextureButton> specialDoors)
    {
        var button = new TextureButton
        {
            Name = $"Door{door.Route.Destination}",
            Position = door.Bounds.Position,
            Size = door.Bounds.Size,
            IgnoreTextureSize = true
        };

        string destination = CampusIndicator.RoomName(door.Route.Destination);

        if (TouchInput is null)
        {
            button.Pressed += PressDoor;
            hint.Bind(button, destination, requiresFollower: door.Route.RequiresFollower);
        }
        else
        {
            button.MouseFilter = MouseFilterEnum.Ignore;
            button.FocusMode = FocusModeEnum.None;
            button.AccessibilityName = destination;
        }

        if (door.Route.RequiresFollower)
            specialDoors.Add(button);

        parent.AddChild(button);

        return button;

        void PressDoor()
        {
            if (door.Route.RequiresFollower && HasFollower?.Invoke() != true)
                return;

            if (!SelectClassmateUnderPointer(button))
                EnterDoor(door);
        }
    }

    internal bool IsTouchDoorAt(Vector2 position)
    {
        Vector2 globalPosition = GetGlobalTransform() * position;

        foreach (TouchDoor door in TouchDoors!)
        {
            if (door.Button.GetGlobalRect().HasPoint(globalPosition) && door.Button.IsVisibleInTree())
                return true;
        }

        return false;
    }

    internal void EnterDoor(Door door)
    {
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

    internal struct ProjectionPass(Camera3D? camera, Vector2 displaySize, Vector2 scale)
    {
        private Rect2? _renderRect;

        internal Vector2? Project(Vector3 worldPoint)
        {
            if (camera is null || !camera.IsPositionInFrustum(worldPoint))
                return null;

            Rect2 renderRect = _renderRect ??= camera.GetViewport().GetVisibleRect();
            Vector2 projected = camera.UnprojectPosition(worldPoint);
            Vector2 centered = (projected - renderRect.GetCenter()) / renderRect.Size;
            Vector2 anchor = displaySize / 2 + centered * scale * displaySize;

            return new Rect2(Vector2.Zero, displaySize).HasPoint(anchor) ? anchor : null;
        }
    }

    private readonly record struct HotspotBounds(TextureButton Button, Rect2 Bounds);
    internal readonly record struct TouchDoor(TextureButton Button, Door Exit);

    private readonly record struct RoomRead(Backdrop[] Layers, Room? Geometry, bool Navigation, bool PrepareCollisions = false);

    internal readonly record struct RoomFrame(Rect2 Source, float Width, Rect2? OverlaySource = null)
    {
        internal float ViewportWidthFactor => UiLayout.Frame.Aspect() / Source.Size.Aspect();

        // Cover the canvas on both axes without resizing the GPU target between rooms.
        internal Vector2 ProjectionScale
        {
            get
            {
                Vector2 scale = Source.Size / UiLayout.Frame;

                return scale / Mathf.Min(scale.X, scale.Y);
            }
        }

        internal Vector2I PhotoSize => new(Mathf.RoundToInt(Width), FrameSize.Y);

        internal Node3D BuildGeometry(byte[] modelBytes, Texture2D? additive, List<ShaderMaterial>? additiveMaterials = null, bool prepareCollisions = false)
        {
            using Dictionary? builtInTextures = CampusRoomGeometry.FindBuiltInTextures(modelBytes);
            XxModel model = Assets.Instance.ReadModel(modelBytes, skipTextures: builtInTextures is not null);

            return new CampusRoomGeometry(model, additive)
            {
                BuiltInTextures = builtInTextures,
                ArtworkFrame = Source,
                ArtworkWidth = Width,
                AdditiveMaterials = additiveMaterials,
                PrepareCollisions = prepareCollisions
            }.Build();
        }

        internal Rect2 Fit(Vector2 canvas)
        {
            UiLayout.ArtworkFit fit = UiLayout.FitRoom(canvas, Width);

            return new Rect2(Source.Position * fit.Zoom + fit.Offset, Source.Size * fit.Zoom);
        }
    }

    internal readonly record struct RoomArtKey(int RoomId, bool Evening);
    private readonly record struct LoadedBackdrop(Backdrop Definition, Texture2D Texture);
    private sealed record RoomArt(List<LoadedBackdrop> Backdrops, Node3D? Geometry);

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

    internal sealed class PreparedRoomArt(RoomArtKey key) : IDisposable
    {
        private System.Collections.Generic.Dictionary<int, CampusRoomNavigation>? _arrivalNavigation;
        private System.Collections.Generic.Dictionary<int, Room>? _roomDefinitions;
        internal RoomArtKey Key { get; } = key;
        internal System.Collections.Generic.Dictionary<string, Resource?> Backdrops { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal RoomFrame Frame { get; set; } = OriginalFrame;
        internal List<ShaderMaterial>? AdditiveMaterials { get; set; }
        internal Node3D? Geometry { get; set; }
        internal CampusRoomNavigation? Navigation { get; set; }

        public void Dispose()
        {
            Geometry?.Free();
            Geometry = null;

            foreach (Resource? resource in Backdrops.Values)
                resource?.Dispose();

            Backdrops.Clear();
        }

        internal static PreparedRoomArt? ReadInitial(int roomId, bool evening, IEnumerable<int>? arrivalRooms)
        {
            System.Collections.Generic.Dictionary<int, Room> rooms = ReadRooms();

            if (!rooms.TryGetValue(roomId, out Room? room))
                return null;

            PreparedRoomArt? prepared = ReadPreparedRoomArt(new RoomArtKey(roomId, evening), new RoomRead(room.Backdrops, room, true, arrivalRooms is null), []);

            if (prepared is null)
                return null;

            prepared._roomDefinitions = rooms;
            prepared._arrivalNavigation = [];

            // Door selection needs the reciprocal anchor before the next room's artwork is requested.
            foreach (int arrivalRoomId in arrivalRooms ?? rooms.Keys)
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