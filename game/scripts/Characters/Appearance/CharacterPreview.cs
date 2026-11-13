using Godot;

public partial class CharacterPreview : TextureRect
{
    private const float NativeVerticalFov = 0.4f;

    private readonly SubViewport _viewport = new()
    {
        Name = "ModelViewport",
        Size = new Vector2I(629, 584),
        OwnWorld3D = true,
        TransparentBg = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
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
    private Action<byte[]>? _updatePalette;
    private Vector3 _focus;
    private float _yaw;
    private float _pitch;
    private float _distance;
    private MeshInstance3D[] _blinkMeshes = [];
    private float _blinkClock;
    private CharacterModel.WardrobeActions? _wardrobeActions;
    private Action<int, CharacterFaceExpression?>? _changeConversationPose;
    private Action<float, float, double>? _animateFace;
    private Action<Func<int, Vector3?>?>? _setGazeTarget;
    private NativeBlink _nativeBlink = new();
    private AudioStreamPlayer? _voice;
    private VoiceMouth? _voiceMouth;
    private bool _conversation;
    private uint _dirtyOutfitParts;

    internal Vector2I RenderSize
    {
        get;
        init;
    } = new(629, 584);
    internal bool FixedResolution
    {
        get; init;
    }
    internal Rect2? CameraInputArea
    {
        get; init;
    }
    internal TextureRect? CameraCenterMarker
    {
        get; init;
    }
    internal bool EditorInput
    {
        get; init;
    }
    internal bool PreviewAvailable
    {
        get
        {
            return _model is not null && !_unavailable.Visible;
        }
    }

    internal void FrameCreator()
    {
        _focus = new Vector3(0, 10.5f, 0);
        _yaw = _pitch = 0;
        _distance = 58;
        UpdateCamera();
    }

    internal void ResizeEditorViewport(Vector2I logicalSize)
    {
        if (!IsInsideTree())
        {
            return;
        }

        var scale = GetWindow().GetFinalTransform().Scale;
        float pixels = Mathf.Min(scale.X, scale.Y);
        _viewport.Size = new(Math.Max(2, Mathf.RoundToInt(logicalSize.X * pixels)), Math.Max(2, Mathf.RoundToInt(logicalSize.Y * pixels)));
    }

    internal void SetEditorPhysics(bool enabled)
    {
        if (_model is null)
        {
            return;
        }

        foreach (var node in _model.GetChildren())
        {
            if (node is CharacterPhysics or CharacterChestPhysics)
            {
                node.ProcessMode = enabled ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
            }
        }
    }

    internal void FrameHead()
    {
        _focus = new Vector3(0, 18, 0);
        _yaw = _pitch = 0;
        _distance = 10;
        UpdateCamera();
    }

    internal void RenderOnce()
    {
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    internal void ResumeRendering()
    {
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible;
    }

    internal Image Capture()
    {
        return _viewport.GetTexture().GetImage();
    }

    public override void _Ready()
    {
        AddChild(_viewport);
        if (FixedResolution)
        {
            _viewport.Size = RenderSize;
            _viewport.Msaa3D = (Viewport.Msaa)ProjectSettings.GetSetting(
                "rendering/anti_aliasing/quality/msaa_3d", (int)Viewport.Msaa.Msaa8X).AsInt32();
        }
        else
        {
            ViewportResolution.FitWindow(_viewport, RenderSize);
        }

        _viewport.AddChild(_camera);
        if (CameraCenterMarker is { } marker)
        {
            marker.Texture = LoadCameraCenter();
        }

        _viewport.AddChild(_lightingPass);
        Texture = _viewport.GetTexture();
        _unavailable.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_unavailable);
        _unavailable.Hide();
        Hide();
        SetProcess(false);
    }

    internal void Display(
        CharacterCard selected,
        int useCase = 0,
        bool resetCamera = true,
        bool outdoorShoes = false,
        int? conversationClip = null,
        int? thumbnailKind = null,
        CharacterModel.EncounterOutfit? previewOutfit = null)
    {
        if (_model is not null)
        {
            _viewport.RemoveChild(_model);
            _model.QueueFree();
            _model = null;
        }
        _blinkMeshes = [];
        _wardrobeActions = null;
        _updatePalette = null;
        _updateShape = null;
        _changeConversationPose = null;
        _animateFace = null;
        _setGazeTarget = null;
        _nativeBlink = new();
        SetConversationVoice(null);
        _conversation = conversationClip.HasValue;
        _dirtyOutfitParts = 0;
        SetProcess(false);
        _unavailable.Hide();
        CameraCenterMarker?.Hide();
        try
        {
            var lighting = PrepareLighting(resetCamera);
            if (thumbnailKind is { } kind)
            {
                _model = CharacterModel.BuildThumbnail(selected, kind, lighting);
            }
            else
            {
                _model = CharacterModel.Build(
                    selected,
                    useCase,
                    outdoorShoes,
                    editingPose: !resetCamera,
                    out var wardrobeActions,
                    conversationClip,
                    out _changeConversationPose,
                    bindFaceAnimation: animate => _animateFace = animate,
                    bindGazeTarget: setter => _setGazeTarget = setter,
                    lighting: lighting,
                    bindPalette: update => _updatePalette = update,
                    previewOutfit: previewOutfit,
                    bindShape: EditorInput ? update => _updateShape = update : null);
                _wardrobeActions = wardrobeActions;
            }
            _viewport.AddChild(_model);
            _blinkMeshes = _model.GetChildren()
                .OfType<MeshInstance3D>()
                .Where(
                    mesh => mesh.GetBlendShapeCount() > 0)
                .ToArray();
            if (resetCamera)
            {
                _blinkClock = -0.85f;
            }

            SetProcess(_conversation || _blinkMeshes.Length > 0 || _wardrobeActions is not null);
            if (resetCamera)
            {
                ResetCamera();
            }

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

    internal void FrameCatalogThumbnail(int kind = -1)
    {
        if (kind == -2)
        {
            FrameCreator();

            return;
        }
        var meshes = _model?.GetChildren().OfType<MeshInstance3D>().ToArray();
        if (meshes is null || meshes.Length == 0)
        {
            return;
        }

        if (kind is -3 or -4)
        {
            var details = meshes.Where(
                mesh => kind == -4
                ? mesh.Name.ToString().Contains("_mayu", StringComparison.Ordinal)
                : mesh.Name.ToString().Contains("_meL", StringComparison.Ordinal) || mesh.Name.ToString().Contains("_meR", StringComparison.Ordinal)).ToArray();
            if (details.Length > 0)
            {
                meshes = details;
            }
        }
        var bounds = meshes[0].GetAabb();
        foreach (var mesh in meshes.Skip(1))
        {
            bounds = bounds.Merge(mesh.GetAabb());
        }

        _focus = bounds.GetCenter();
        _yaw = _pitch = 0;
        _distance = Mathf.Max(bounds.Size.X, bounds.Size.Y) * 0.6f / Mathf.Tan(NativeVerticalFov * 0.5f) + bounds.Size.Z * 0.5f;
        UpdateCamera();
    }

    internal void FreezeAnimation()
    {
        SetProcess(false);
        if (_model is not null)
        {
            _model.ProcessMode = ProcessModeEnum.Disabled;
        }
    }
    private Action<byte[]>? _updateShape;

    internal void UpdateShape(byte[] fields)
    {
        _updateShape?.Invoke(fields);
    }

    internal void UpdatePalette(byte[] fields)
    {
        _updatePalette?.Invoke(fields);
    }

    internal void OutfitPartChanged(int part)
    {
        _dirtyOutfitParts |= 1u << part;
    }

    internal void ChangeLegwear(bool outdoorShoes)
    {
        _wardrobeActions?.UpdateLegs(outdoorShoes);
        if (_model is not null)
        {
            CharacterLighting.ForModel(_model)?.Refresh();
        }
    }

    internal void ChangeSkirtLength()
    {
        _wardrobeActions?.UpdateSkirt();
    }

    internal void ChangeWardrobePose(bool underwear = false)
    {
        _wardrobeActions?.UpdatePose?.Invoke(underwear);
    }

    internal void SetConversationPose(int clip, CharacterFaceExpression? face)
    {
        _changeConversationPose?.Invoke(clip, face);
        // Expression variants replace face meshes and their materials.
        if (_model is not null)
        {
            CharacterLighting.ForModel(_model)?.Refresh();
        }
    }

    internal void SetConversationCamera(int mode, int speakerHeight, int listenerHeight)
    {
        if (!_conversation || (uint)mode >= 15 || (uint)speakerHeight >= 3 || (uint)listenerHeight >= 3)
        {
            return;
        }

        var table = Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_02.lst") ??
            Assets.Instance.ReadRegisteredMember("jg2p00_", "jg2_00_00_02.lst");
        if (table is null)
        {
            return;
        }

        if (CharacterConversationCamera.Filename(
            table,
            mode,
            speakerHeight,
            listenerHeight) is not { } name)
        {
            return;
        }

        var bytes = Assets.Instance.ReadMember("jg2p01_00_00", name) ??
            Assets.Instance.ReadRegisteredMember("jg2p01_", name);
        if (bytes is null || CharacterConversationCamera.Read(bytes) is not { } native ||
            native.Fov <= 0 || native.Fov >= Mathf.Pi)
        {
            return;
        }
        // 5B41E0: native row-vector Tz * RyRxRz * anchor. The conversation
        // camera's anchor starts as identity (4F2B80); these offsets are ICF data.
        var rotation = new Basis(Vector3.Up, native.Yaw) * new Basis(Vector3.Right, native.Pitch) *
            new Basis(Vector3.Back, native.Roll);
        _camera.Fov = Mathf.RadToDeg(native.Fov);
        _camera.Transform = new(rotation, new Vector3(native.AnchorX, native.AnchorY, native.AnchorZ) +
            rotation.Z * native.Distance);
    }

    internal void SetConversationVoice(AudioStreamPlayer? voice)
    {
        _voice = voice;
        _voiceMouth = voice?.Stream is { } stream ? new VoiceMouth(stream) : null;
    }

    internal void PlaceConversationModel(float x, float yawDegrees)
    {
        if (_model is not { } model)
        {
            return;
        }

        model.Position = new(x, 0, 0);
        model.RotationDegrees = new(0, yawDegrees, 0);
    }

    internal void SetConversationPartner(CharacterPreview? other)
    {
        _setGazeTarget?.Invoke(other is null ? null : other.ConversationTarget);
    }

    private Vector3? ConversationTarget(int frame)
    {
        if (_model is not { } model || !GodotObject.IsInstanceValid(model))
        {
            return null;
        }

        string name = frame == 19 ? "AS00_N_megane" : "a01_J_Kokan_010";
        foreach (var rig in model.GetChildren().OfType<Skeleton3D>())
        {
            if (rig.FindBone(name) is var bone && bone >= 0)
            {
                return model.ToGlobal(rig.GetBoneGlobalPose(bone).Origin);
            }
        }

        return null;
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
        {
            return;
        }
        // Apply only the latest value for each edited part on this frame.
        while (_dirtyOutfitParts != 0)
        {
            int part = System.Numerics.BitOperations.TrailingZeroCount(_dirtyOutfitParts);
            _dirtyOutfitParts &= ~(1u << part);
            _wardrobeActions?.UpdateMaterial(part);
        }
        if (_conversation)
        {
            float mouth = _voice is { } voice && GodotObject.IsInstanceValid(voice)
                ? _voiceMouth?.Sample(voice.GetPlaybackPosition(), voice.Playing) ?? 0 : 0;
            _animateFace?.Invoke(_nativeBlink.Update(delta), mouth, delta);

            return;
        }
        _blinkClock += (float)delta;
        float closure = _blinkClock < 0.08f
            ? Mathf.Clamp(_blinkClock / 0.08f, 0, 1)
            : Mathf.Clamp((0.22f - _blinkClock) / 0.14f, 0, 1);
        foreach (var mesh in _blinkMeshes)
        {
            if (mesh.GetBlendShapeCount() > 0)
            {
                mesh.SetBlendShapeValue(0, closure);
            }
        }
        if (_blinkClock >= 0.22f)
        {
            _blinkClock = -(1.5f + 3 * Random.Shared.NextSingle());
        }
    }

    public override bool _HasPoint(Vector2 point)
    {
        return (CameraInputArea ?? new Rect2(Vector2.Zero, Size)).HasPoint(point);
    }

    internal bool HandlesCameraButton(InputEvent input)
    {
        return _model is not null && IsVisibleInTree() &&
        MakeInputLocal(input) is InputEventMouseButton mouse && _HasPoint(mouse.Position);
    }

    public override void _Input(InputEvent input)
    {
        if (EditorInput || _conversation || _model is null || !IsVisibleInTree() || input is not InputEventKey { Pressed: true, Echo: false } key ||
            (key.PhysicalKeycode != Key.R && key.Keycode != Key.R))
        {
            return;
        }

        ResetCamera();
        GetViewport().SetInputAsHandled();
    }

    public override void _GuiInput(InputEvent input)
    {
        if (_model is null)
        {
            return;
        }

        if (EditorInput && input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            _distance = Mathf.Clamp(_distance + (wheel.ButtonIndex == MouseButton.WheelUp ? -2 : 2), 10, 80);
            UpdateCamera();
            AcceptEvent();

            return;
        }
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button)
        {
            if (CameraCenterMarker is { } marker)
            {
                marker.Visible = button.Pressed ||
                    (button.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right)) != 0;
            }

            return;
        }
        if (input is not InputEventMouseMotion motion)
        {
            return;
        }

        var buttons = motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Right);
        if (CameraCenterMarker is { } center)
        {
            center.Visible = buttons != 0;
        }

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
        _camera.Fov = Mathf.RadToDeg(NativeVerticalFov);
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
            {
                return null;
            }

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
