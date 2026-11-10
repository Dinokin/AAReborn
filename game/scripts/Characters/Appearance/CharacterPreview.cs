using Godot;

public partial class CharacterPreview : TextureRect
{
    private const float NativeVerticalFov = 0.4f;
    private static readonly Vector3 KeyLightDirection = new(0, 0.34202006f, 0.93969256f);

    private readonly SubViewport _viewport = new()
    {
        Name = "ModelViewport",
        Size = new Vector2I(629, 584),
        OwnWorld3D = true,
        TransparentBg = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        Msaa3D = Viewport.Msaa.Msaa4X,
    };
    private readonly Camera3D _camera = new()
    {
        Name = "ModelCamera",
        Fov = Mathf.RadToDeg(NativeVerticalFov),
        Near = 0.1f,
        Far = 200,
        Current = true,
    };
    private readonly Label _unavailable = new()
    {
        Text = "3D preview unavailable",
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        MouseFilter = MouseFilterEnum.Ignore,
    };
    private Node3D? _model;
    private Vector3 _focus;
    private float _yaw;
    private float _pitch;
    private float _distance;
    private MeshInstance3D[] _blinkMeshes = [];
    private WardrobeContactShadows? _contactShadows;
    private bool _shadowsEnabled;
    private float _blinkClock;
    private CharacterModel.WardrobeActions? _wardrobeActions;
    private Action<int>? _changeConversationPose;
    private bool _conversation;
    private uint _dirtyOutfitParts;

    internal Vector2I RenderSize { get; init; } = new(629, 584);
    internal Rect2? CameraInputArea { get; init; }
    internal TextureRect? CameraCenterMarker { get; init; }
    internal bool IsWardrobe { get; init; }

    public override void _Ready()
    {
        AddChild(_viewport);
        ViewportResolution.FitWindow(_viewport, RenderSize);
        _viewport.AddChild(_camera);
        if (CameraCenterMarker is { } marker)
            marker.Texture = LoadCameraCenter();
        _shadowsEnabled = GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true;
        var light = new DirectionalLight3D
        {
            Name = "CharacterKeyLight",
            ShadowEnabled = _shadowsEnabled,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = 100,
            // Close-up skin contours need a small offset to keep self-shadows attached.
            ShadowBias = 0.03f,
            ShadowNormalBias = 0.08f,
            Position = KeyLightDirection * 30,
        };
        _viewport.AddChild(light);
        light.LookAt(Vector3.Zero);
        Texture = _viewport.GetTexture();
        _unavailable.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_unavailable);
        _unavailable.Hide();
        Hide();
        SetProcess(false);
    }

    internal void Display(CharacterCard selected, int useCase = 0, bool resetCamera = true, bool outdoorShoes = false,
        int? conversationClip = null)
    {
        if (_model is not null)
        {
            _viewport.RemoveChild(_model);
            _model.QueueFree();
            _model = null;
        }
        _blinkMeshes = [];
        _contactShadows = null;
        _wardrobeActions = null;
        _changeConversationPose = null;
        _conversation = conversationClip.HasValue;
        _dirtyOutfitParts = 0;
        SetProcess(false);
        _unavailable.Hide();
        CameraCenterMarker?.Hide();
        try
        {
            _model = CharacterModel.Build(selected, useCase, outdoorShoes, editingPose: !resetCamera,
                out var wardrobeActions, conversationClip, out _changeConversationPose, wardrobeLighting: IsWardrobe);
            _wardrobeActions = wardrobeActions;
            _viewport.AddChild(_model);
            _blinkMeshes = _model.GetChildren().OfType<MeshInstance3D>()
                .Where(mesh => mesh.GetBlendShapeCount() > 0).ToArray();
            if (IsWardrobe)
                _contactShadows = WardrobeContactShadows.Attach(_model, _camera, KeyLightDirection, _shadowsEnabled);
            if (resetCamera)
                _blinkClock = -0.85f;
            SetProcess(_blinkMeshes.Length > 0 || _wardrobeActions is not null);
            if (resetCamera)
                ResetCamera();
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible;
            MouseFilter = _conversation ? MouseFilterEnum.Ignore : MouseFilterEnum.Stop;
            Texture = _viewport.GetTexture();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
        {
            GD.PushWarning($"Could not preview '{selected.Member.CardFilename}'. {error.Message}");
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            MouseFilter = MouseFilterEnum.Ignore;
            Texture = null;
            _unavailable.Show();
        }
        Show();
    }

    internal void OutfitPartChanged(int part) => _dirtyOutfitParts |= 1u << part;
    internal void ChangeLegwear(bool outdoorShoes) => _wardrobeActions?.UpdateLegs(outdoorShoes);
    internal void ChangeSkirtLength() => _wardrobeActions?.UpdateSkirt();
    internal void ChangeWardrobePose(bool underwear = false) => _wardrobeActions?.UpdatePose?.Invoke(underwear);
    internal void SetConversationPose(int clip)
    {
        if (CharacterPose.IsClipIndex(clip))
            _changeConversationPose?.Invoke(clip);
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
            return;
        // Apply only the latest value for each edited part on this frame.
        while (_dirtyOutfitParts != 0)
        {
            int part = System.Numerics.BitOperations.TrailingZeroCount(_dirtyOutfitParts);
            _dirtyOutfitParts &= ~(1u << part);
            _wardrobeActions?.UpdateMaterial(part);
        }
        _blinkClock += (float)delta;
        float closure = _blinkClock < 0.08f
            ? Mathf.Clamp(_blinkClock / 0.08f, 0, 1)
            : Mathf.Clamp((0.22f - _blinkClock) / 0.14f, 0, 1);
        foreach (var mesh in _blinkMeshes)
        {
            mesh.SetBlendShapeValue(0, closure);
            _contactShadows?.Blink(mesh, closure);
        }
        if (_blinkClock >= 0.22f)
            _blinkClock = -(1.5f + 3 * Random.Shared.NextSingle());
    }

    public override bool _HasPoint(Vector2 point) => (CameraInputArea ?? new Rect2(Vector2.Zero, Size)).HasPoint(point);

    internal bool HandlesCameraButton(InputEvent input) =>
        _model is not null && IsVisibleInTree() &&
        MakeInputLocal(input) is InputEventMouseButton mouse && _HasPoint(mouse.Position);

    public override void _Input(InputEvent input)
    {
        if (_conversation || _model is null || !IsVisibleInTree() || input is not InputEventKey { Pressed: true, Echo: false } key ||
            (key.PhysicalKeycode != Key.R && key.Keycode != Key.R))
            return;
        ResetCamera();
        GetViewport().SetInputAsHandled();
    }

    public override void _GuiInput(InputEvent input)
    {
        if (_model is null)
            return;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button)
        {
            if (CameraCenterMarker is { } marker)
                marker.Visible = button.Pressed ||
                    (button.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0;
            return;
        }
        if (input is not InputEventMouseMotion motion)
            return;
        var buttons = motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right);
        if (CameraCenterMarker is { } center)
            center.Visible = buttons != 0;
        var delta = motion.Relative;
        switch (buttons)
        {
            case MouseButtonMask.Left:
                _yaw = (_yaw + delta.X * 0.01f) % Mathf.Tau;
                _pitch = (_pitch + delta.Y * 0.05f) % Mathf.Tau;
                break;
            case MouseButtonMask.Right:
                _distance = Mathf.Clamp(_distance + delta.X * 0.1f, 10, 80);
                _focus.Y = Mathf.Clamp(_focus.Y - delta.Y * 0.1f, 0, 22);
                break;
            case MouseButtonMask.Left | MouseButtonMask.Right:
                var horizontal = Basis.FromEuler(new Vector3(0, _yaw, 0)) * new Vector3(delta.X, 0, delta.Y) * 0.1f;
                var ground = new Vector2(_focus.X + horizontal.X, _focus.Z + horizontal.Z).LimitLength(1.6f);
                _focus.X = ground.X;
                _focus.Z = ground.Y;
                break;
            default:
                return;
        }
        UpdateCamera();
        AcceptEvent();
    }

    internal void ResetCamera()
    {
        CameraCenterMarker?.Hide();
        _focus = new Vector3(0, _conversation ? 17 : 11, 0);
        _yaw = _pitch = 0;
        _distance = _conversation ? 29 : 60;
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        var orbit = Basis.FromEuler(new Vector3(_pitch, _yaw, 0));
        _camera.Transform = new Transform3D(orbit, _focus + orbit.Z * _distance);
        if (CameraCenterMarker is { } marker)
        {
            // The native marker is a two-unit billboard at the center of projection.
            float diameter = Size.Y / (Mathf.Tan(NativeVerticalFov * 0.5f) * _distance);
            marker.Size = new Vector2(diameter, diameter);
            marker.Position = Position + (Size - marker.Size) * 0.5f;
        }
    }

    private static Texture2D? LoadCameraCenter()
    {
        try
        {
            if (Assets.Instance.ReadMember("base", "centerXX.xx") is not { } bytes ||
                !XxModel.Read(bytes).Textures.TryGetValue("Target.tga", out var target))
                return null;

            using var image = new Image();
            return image.LoadTgaFromBuffer(target) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            GD.PushWarning($"Could not load the wardrobe camera marker. {error.Message}");
            return null;
        }
    }
}
