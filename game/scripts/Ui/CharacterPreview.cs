using Godot;

public partial class CharacterPreview : TextureRect
{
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
        Fov = Mathf.RadToDeg(0.4f),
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
    private float _blinkClock;
    private CharacterModel.WardrobeActions? _wardrobeActions;
    private uint _dirtyOutfitParts;

    internal Vector2I RenderSize { get; init; } = new(629, 584);

    public override void _Ready()
    {
        _viewport.Size = RenderSize;
        AddChild(_viewport);
        _viewport.AddChild(_camera);
        var light = new DirectionalLight3D
        {
            Name = "CharacterKeyLight",
            ShadowEnabled = GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = 100,
            ShadowBias = 0.1f,
            ShadowNormalBias = 1.25f,
            Position = new Vector3(0, 0.34202006f, 0.93969256f) * 30,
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

    internal void Display(CharacterCard selected, int useCase = 0, bool resetCamera = true, bool outdoorShoes = false)
    {
        var previous = _model;
        bool keepPose = !resetCamera && _wardrobeActions is not null && previous is not null;
        var motion = keepPose ? previous!.GetNode<CharacterPhysics>("CharacterPhysics").CaptureMotion() : null;
        if (previous is not null)
        {
            _viewport.RemoveChild(previous);
            previous.QueueFree();
            _model = null;
        }
        _blinkMeshes = [];
        _wardrobeActions = null;
        _dirtyOutfitParts = 0;
        SetProcess(false);
        _unavailable.Hide();
        try
        {
            _model = CharacterModel.Build(selected, useCase, outdoorShoes, out var wardrobeActions);
            _wardrobeActions = wardrobeActions;
            _viewport.AddChild(_model);
            if (keepPose)
                TransferPose(previous!, _model);
            if (motion is not null)
                _model.GetNode<CharacterPhysics>("CharacterPhysics").RestoreMotion(motion);
            _blinkMeshes = _model.GetChildren().OfType<MeshInstance3D>()
                .Where(mesh => mesh.GetBlendShapeCount() > 0).ToArray();
            if (!keepPose)
                _blinkClock = -0.85f;
            SetProcess(_blinkMeshes.Length > 0 || _wardrobeActions is not null);
            if (resetCamera)
                ResetCamera();
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible;
            MouseFilter = MouseFilterEnum.Stop;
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

    private static void TransferPose(Node3D previous, Node3D current)
    {
        var chest = previous.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics");
        foreach (var rig in current.GetChildren().OfType<Skeleton3D>())
        {
            if (previous.GetNodeOrNull<Skeleton3D>(new NodePath(rig.Name.ToString())) is not { } oldRig)
                continue;
            for (int bone = 0; bone < rig.GetBoneCount(); bone++)
            {
                int oldBone = oldRig.FindBone(rig.GetBoneName(bone));
                if (oldBone >= 0 && chest?.DrivesBone(oldRig, oldBone) != true &&
                    rig.GetBoneRest(bone).IsEqualApprox(oldRig.GetBoneRest(oldBone)))
                    rig.SetBonePose(bone, oldRig.GetBonePose(oldBone));
            }
        }
    }

    internal void OutfitPartChanged(int part) => _dirtyOutfitParts |= 1u << part;
    internal void ChangeLegwear(bool outdoorShoes) => _wardrobeActions?.UpdateLegs(outdoorShoes);
    internal void ChangeSkirtLength() => _wardrobeActions?.UpdateSkirt();
    internal void ChangeWardrobePose(bool underwear = false) => _wardrobeActions?.UpdatePose?.Invoke(underwear);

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
            mesh.SetBlendShapeValue(0, closure);
        if (_blinkClock >= 0.22f)
            _blinkClock = -(1.5f + 3 * Random.Shared.NextSingle());
    }

    internal bool HandlesCameraButton(InputEvent input) =>
        _model is not null && IsVisibleInTree() &&
        MakeInputLocal(input) is InputEventMouseButton mouse && new Rect2(Vector2.Zero, Size).HasPoint(mouse.Position);

    public override void _Input(InputEvent input)
    {
        if (_model is null || !IsVisibleInTree() || input is not InputEventKey { Pressed: true, Echo: false } key ||
            (key.PhysicalKeycode != Key.R && key.Keycode != Key.R))
            return;
        ResetCamera();
        GetViewport().SetInputAsHandled();
    }

    public override void _GuiInput(InputEvent input)
    {
        if (_model is null || input is not InputEventMouseMotion motion)
            return;
        var buttons = motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right);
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
        _focus = new Vector3(0, 11, 0);
        _yaw = _pitch = 0;
        _distance = 60;
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        var orbit = Basis.FromEuler(new Vector3(_pitch, _yaw, 0));
        _camera.Transform = new Transform3D(orbit, _focus + orbit.Z * _distance);
    }
}
