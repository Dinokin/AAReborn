using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Rooms;
using AAReborn.Settings;
using AAReborn.Ui.Encounter;
using Godot;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;
using static AAReborn.Rendering.Rooms.CampusRoomArt;
using static AAReborn.Rendering.Rooms.RoomBackdrop;
using static AAReborn.Rendering.Rooms.RoomViewport;
using CharacterDrawOrder = AAReborn.Rendering.Characters.Shared.Materials.CharacterDrawOrder;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;

namespace AAReborn.Ui.Campus;

public partial class CampusRoomView : Control
{
    private const float VisibleFrameLeft = 0.10f;
    private const float VisibleFrameRight = 0.90f;
    private const float VisibleFrameTop = 0.20f;
    private const float VisibleFrameBottom = 0.88f;
    private static Shader? _conversationComposite;
    private readonly List<TextureRect> _roomImages = [];
    private SubViewport? _actorViewport;
    private RoomFrame _artworkFrame = RoomFrame.Original;
    private Camera3D? _camera;
    private CharacterLightingBinding? _campusLighting;
    private CharacterDrawOrder? _characterOrder;
    private Door? _clickedDoor;
    private TextureButton? _clothesButton;
    private ColorRect? _dialogueDim;
    private ColorRect? _dialogueHeader;
    private bool _hasRoomGeometry;
    private bool _hasSpeechBubbles;
    private Control? _layers;
    private bool _lightingEvening;
    private int _lightingRoom;
    private bool _priorDebanding;
    private Action? _refreshComposite;
    private ShaderMaterial? _roomDimMaterial;
    private bool _roomDrawPending;
    private float _roomFov;
    private TextureRect? _roomImage;
    private Node3D? _scenery;
    private bool _upscaleRoom;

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

    private Dictionary<int, Room> Rooms => CampusRooms.Rooms;
    internal CampusRoomRoutes Routes => CampusRooms.Routes;

    internal CampusRoomArt Art { get; } = new();
    internal CampusRoomState CampusRooms => Art.CampusRooms;

    internal event Action<int>? DoorSelected;
    internal event Action<int>? SpecialDoorSelected;
    internal event Action<Vector2>? FloorSelected;
    internal event Action? StatueSelected;
    internal event Action? ClothesSelected;
    internal event Action? ClubChangeSelected;

    internal CampusAnchorPath PathToStatue(Vector3 start) => Routes.PathToHotspot(PresentedRoom, start, Rooms.GetValueOrDefault(PresentedRoom)?.Statue?.Anchor);

    internal CampusAnchorPath PathToClubDesk(Vector3 start) => Routes.PathToHotspot(PresentedRoom, start, Rooms.GetValueOrDefault(PresentedRoom)?.ClubChange?.Anchor);

    internal CampusAnchorPath PathToClothes(Vector3 start) => Routes.PathToHotspot(PresentedRoom, start, Rooms.GetValueOrDefault(PresentedRoom)?.Clothes?.Anchor);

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

    internal IReadOnlyList<Vector3> PathIntoView(Vector3 start)
    {
        if (_camera is null)
            return [];

        Transform3D camera = _camera.Transform;
        Vector2 canvas = Size;
        Rect2 frame = _artworkFrame.Fit(canvas);

        return Routes.PathIntoView(PresentedRoom, start, IsInView);

        bool IsInView(Vector3 position)
        {
            Vector2 screen = RoomCameraFrame.Project(camera, _roomFov, position);

            screen = Vector2.One / 2 + (frame.Position + screen * frame.Size) / canvas;

            return screen.X is >= VisibleFrameLeft and <= VisibleFrameRight && screen.Y is >= VisibleFrameTop and <= VisibleFrameBottom;
        }
    }

    internal CampusDoorPath PathToDoor(Vector3 start, int destination) => Routes.PathToDoor(PresentedRoom, start, destination, _clickedDoor?.Route);

    internal IReadOnlyList<Vector3> PathToSpecialDoor(Vector3 start, int destination) => Routes.PathToSpecialDoor(PresentedRoom, start, destination, _clickedDoor?.Route);

    public override void _ExitTree()
    {
        Art.ClearRoomArt();
        CampusRooms.ClearNavigation();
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
            _camera.Environment = CharacterDisplayEnvironment.Create();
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
            RoomArt? art = Art.LoadRoomArt(new RoomArtKey(roomId, evening), room);

            if (art is null)
            {
                layers.Free();

                return null;
            }

            RoomFrame frame = art.Frame;

            var hint = new CampusIndicator
            {
                Name = "DoorHint"
            };

            TextureRect image = AddRoomImage(AddBackdropClip(layers), art, this);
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

            bool hasForeground = AddForegrounds(layers, art);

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

            if (frame != RoomFrame.Original)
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
                _roomImage = image;
                _roomDimMaterial = hasForeground ? null : (ShaderMaterial)image.Material;

                layers.Resized += QueueRoomDraw;
                AddChild(layers);
                layers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                _layers = layers;
                hint.VisibilityChanged += RefreshHint;

                if (_dialogueDim is not null)
                    RefreshDialogueDim();

                _camera = camera;
                _roomFov = roomFov;
                PresentedRoom = roomId;
                PresentedEvening = evening;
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

    internal Control CreateEncounterBackdrop(int roomId, bool evening) => Create(Art, new RoomArtKey(roomId, evening), roomId == PresentedRoom && evening == PresentedEvening && _scenery is not null ? BindLiveRoom : null);

    private void BindLiveRoom(Control layers, RoomArt art)
    {
        BindRoomImage(AddRoomImage(layers, art, this));
    }

    private void PrepareActorViewport(RoomFrame frame)
    {
        // Keep the actor tree alive across room switches. Leaving the tree destroys the native simulations.
        _artworkFrame = frame;

        if (_actorViewport is null)
        {
            _actorViewport = CreateViewport();
            AddChild(_actorViewport);
            ViewportResolution.FitWindow(_actorViewport, null, applyGsr: ApplyGsr);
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

    internal void BindDialogueDim(Control conversation, ColorRect dim, ColorRect header, CharacterPreview preview)
    {
        // Start compilation while the speaker is being prepared, before the first visible canvas draw.
        if (_conversationComposite is null && _roomDimMaterial is not null && header.Color.A == 1)
        {
            _conversationComposite = GD.Load<Shader>("res://game/shaders/ui/conversation_composite.gdshader");
            _conversationComposite.GetRid();
        }

        ShaderMaterial? combined = null;
        Shader? original = null;
        uint previewLayer = preview.VisibilityLayer;
        _refreshComposite = RefreshComposite;
        header.Resized += RefreshDialogueDim;
        preview.Resized += RefreshDialogueDim;
        preview.ConversationSurfaceChanged += RefreshDialogueDim;
        conversation.VisibilityChanged += Refresh;
        conversation.TreeExiting += Clear;
        Refresh();

        void Refresh()
        {
            _dialogueDim = conversation.IsVisibleInTree() ? dim : null;
            _dialogueHeader = _dialogueDim is null ? null : header;
            RefreshDialogueDim();
        }

        void Clear()
        {
            header.Resized -= RefreshDialogueDim;
            preview.Resized -= RefreshDialogueDim;
            preview.ConversationSurfaceChanged -= RefreshDialogueDim;
            conversation.VisibilityChanged -= Refresh;
            _dialogueDim = null;
            _dialogueHeader = null;
            RefreshDialogueDim();
            _refreshComposite = null;
        }

        void RefreshComposite()
        {
            if (_roomImage is not null)
                _roomImage.Visible = _dialogueDim is null || (!preview.ConversationCovered && _dialogueDim.Color.A != 1);

            bool direct = _conversationComposite is not null && _dialogueDim is not null && !dim.Visible && header.Color.A == 1 && preview.IsVisibleInTree() && preview.Texture is not null && preview.Size == Size && CanCombineDialogue(conversation);

            if (combined is not null && (!direct || combined != _roomDimMaterial))
            {
                combined.SetShaderParameter("closeup", default);
                combined.Shader = original!;
                combined = null;
                header.Show();
                preview.VisibilityLayer = previewLayer;
            }

            if (!direct)
                return;

            if (combined is null)
            {
                combined = _roomDimMaterial!;
                original = combined.Shader;
                combined.Shader = _conversationComposite;
                combined.SetShaderParameter("artwork", original.ResourcePath == "res://game/shaders/ui/room_artwork.gdshader");
                // The close-up viewport keeps updating even when its own canvas draw is masked.
                preview.VisibilityLayer = 0;
                header.Hide();
            }

            combined.SetShaderParameter("closeup", preview.Texture!);
            combined.SetShaderParameter("header", new Vector4(header.Color.R, header.Color.G, header.Color.B, header.Size.Y / Size.Y));
        }
    }

    private bool CanCombineDialogue(Control conversation)
    {
        // Anything drawn between the room and the preview must stay behind the speaker.
        if (_layers?.GetNode<CampusIndicator>("Hotspots/DoorHint").Visible != false || GetNodeOrNull<Control>("TouchChoices") is not null)
            return false;

        Node parent = GetParent();

        for (int index = GetIndex() + 1, end = conversation.GetIndex(); index < end; index++)
        {
            if (parent.GetChild(index) is CanvasItem { Visible: true } and not CampusSpeechBubbles)
                return false;
        }

        return true;
    }

    private void RefreshHint()
    {
        if (_dialogueDim is not null)
            RefreshDialogueDim();
    }

    internal void SetSpeechBubblesVisible(bool visible)
    {
        if (_hasSpeechBubbles == visible)
            return;

        _hasSpeechBubbles = visible;

        if (_dialogueDim is not null)
            RefreshDialogueDim();

        foreach (TextureRect image in _roomImages)
        {
            if (image.GetViewport() is not EncounterScreen.EncounterBackgroundViewport)
                continue;

            QueueRoomDraw();

            break;
        }
    }

    private void RefreshDialogueDim()
    {
        // Foregrounds and speech bubbles must be darkened after they are drawn.
        if (_dialogueDim is not null)
            _dialogueDim.Visible = _dialogueDim.Color.A == 1 || _roomDimMaterial is null || _hasSpeechBubbles;

        _roomDimMaterial?.SetShaderParameter("dim", !_hasSpeechBubbles && _dialogueDim is not null ? _dialogueDim.Color : default);
        _refreshComposite?.Invoke();

        if (_roomImage is not null)
            ClipBackdrop(_roomImage, _dialogueHeader is { Visible: true, Color.A: 1 } header ? header.Size.Y : 0);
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

    private void ApplyGsr(bool enabled)
    {
        _upscaleRoom = enabled;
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
            Viewport viewport = image.GetViewport();
            var direct = false;

            if (viewport is EncounterScreen.EncounterBackgroundViewport encounter)
                direct = encounter.SetLiveRoom(image, live ? texture : null, _hasSpeechBubbles);
            else if (viewport is SubViewport { Disable3D: true } backdrop)
                backdrop.RenderTargetUpdateMode = mode;

            var material = (ShaderMaterial)image.Material;
            material.SetShaderParameter("room_image", direct || texture is null ? default(Variant) : texture);
            material.SetShaderParameter("use_gsr", _upscaleRoom && viewport is not EncounterScreen.EncounterBackgroundViewport);
            // The map masks the campus canvas, but a reparented encounter can still use this viewport.
            visible |= image.IsVisibleInTree() && (image != _roomImage || VisibilityLayer != 0);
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
}