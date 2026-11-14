using System.Buffers.Binary;
using Godot;

public partial class EncounterScreen : Control
{
    private static readonly Vector2I FrameSize = new(1280, 720);
    private const int EndButtonInset = 10;
    private const int CameraFloatCount = 8;
    private const float CameraFarDistance = 200;
    private const int StylePropColumn = 23;
    private EncounterMotion _motion = null!;
    private CampusEncounterRequest _request = null!;
    private int _playerSeat;
    private Node3D? _male;
    private Camera3D _camera = null!;
    private CameraPose _resetCamera;
    private CameraPose _cameraPose;
    private Node3D _stage = null!;
    private TextureButton _endButton = null!;
    private Node3D? _prop;
    private string? _propMember;
    private EncounterStyle? _style;
    private bool _swapped;
    private double _elapsed;
    private bool _ending;

    internal event Action? EndRequested;
    internal event Action? SelectCueRequested;
    internal event Action<EncounterStyle, bool>? PositionChanged;
    internal event Action<CampusThreeCharacterEncounter>? ThreeCharacterEncounterStarted;
    internal CampusEncounterSession Session
    {
        get;
        private init;
    } = null!;

    internal static EncounterScreen Build(
        CampusEncounterRequest request,
        RosterMember initiator,
        RosterMember recipient,
        int playerSeat,
        Control backdrop,
        CampusEncounterSession session,
        IReadOnlyList<EncounterStyle> styles,
        CampusPeriod period = CampusPeriod.BeforeClass)
    {
        EncounterMotion? motion = null;
        Texture2D end;
        CameraPose camera;
        EncounterLighting lightingState;
        try
        {
            end = Assets.Instance.Texture("sph_99_00_00.tga") ??
                throw new InvalidDataException("The original End button artwork is missing.");
            // Native original slot zero is the context player, unless flag 0x80000
            // reverses the initial ordering. Role swaps do not change this identity.
            bool initiatorFirst = (request.InitiatorSeat == playerSeat) == ((session.RouteFlags & CampusEncounterSession.ReversedOriginalOrderFlag) == 0);
            lightingState = new EncounterLighting(period, initiatorFirst);
            motion = EncounterMotion.Build(
                initiator,
                recipient,
                request.Route,
                initiatorLighting: lightingState.InitiatorBinding,
                recipientLighting: lightingState.RecipientBinding);
            FormattableString cameraName = $"cam_intro_{motion.IntroCameraId:00}.icf";
            string member = FormattableString.Invariant(cameraName);
            camera = LoadCamera(member) ?? throw new FileNotFoundException($"The original encounter camera '{member}' is missing.", member);
        }
        catch
        {
            motion?.Initiator.Free();
            motion?.Recipient.Free();
            backdrop.Free();
            throw;
        }

        var screen = new EncounterScreen
        {
            Name = "EncounterScreen",
            _motion = motion,
            _request = request,
            _playerSeat = playerSeat,
            Session = session,
            _male = initiator.Gender == 0 ? motion.Initiator : recipient.Gender == 0 ? motion.Recipient : null,
            _lighting = lightingState,
        };
        screen.AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        screen.AddModels(camera);
        screen.ApplyBodyVisibility();
        var prop = EncounterProps.ForIntro(request.Room, motion.IntroCameraId);
        screen.SetProp(prop);
        screen.AddEndButton(end);
        screen.AddEncounterControls(
            styles,
            session.PairMode,
            screen.TryPosition,
            () => session.CompatibilityBand,
            screen.TrySwapRoles,
            screen.TryWardrobe,
            () => screen.SelectCueRequested?.Invoke(),
            screen._motion.WardrobeState);
        screen.InitializeEncounterAudio(initiator, recipient);
        screen.InitializePreferenceHearts();
        screen.RotateLighting();

        return screen;
    }

    private readonly record struct CameraPose(
        Vector3 Angles,
        Vector3 Target,
        float Dolly,
        float Fov);

    private static CameraPose? LoadCamera(string member)
    {
        if (Assets.Instance.ReadMember("jg2p09_01_00", member) is not { } bytes)
        {
            return null;
        }

        Span<float> values = stackalloc float[CameraFloatCount];
        if (bytes.Length < values.Length * sizeof(float))
        {
            string computedMessage4 = $"The original encounter camera '{member}' is truncated.";
            throw new InvalidDataException(computedMessage4);
        }

        for (int index = 0; index < values.Length; index++)
        {
            int offset = index * sizeof(float);
            var encoded = bytes.AsSpan(offset);
            values[index] = BinaryPrimitives.ReadSingleLittleEndian(encoded);
            if (!float.IsFinite(values[index]))
            {
                string computedMessage5 = $"The original encounter camera '{member}' has invalid coordinates.";
                throw new InvalidDataException(computedMessage5);
            }
        }
        if (values[4] is <= 0 or >= Mathf.Pi)
        {
            string computedMessage6 = $"The original encounter camera '{member}' has an invalid field of view.";
            throw new InvalidDataException(computedMessage6);
        }

        // 0x5B41E0 composes the local Z dolly, yaw/pitch/roll and scene anchor.
        var angles = new Vector3(values[0], values[1], values[2]);
        var target = new Vector3(values[5], values[6], values[7]);
        float fov = Mathf.RadToDeg(values[4]);

        return new(
            angles,
            target,
            values[3],
            fov);
    }

    private void AddModels(CameraPose camera)
    {
        var viewport = new SubViewport
        {
            Name = "EncounterViewport",
            Size = FrameSize,
            OwnWorld3D = true,
            TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible,
        };
        AddChild(viewport);
        ViewportResolution.FitWindow(viewport, FrameSize);
        _stage = new Node3D
        {
            Name = "Stage"
        };
        viewport.AddChild(_stage);
        _stage.AddChild(_motion.Initiator);
        _stage.AddChild(_motion.Recipient);
        _camera = new Camera3D
        {
            Name = "EncounterCamera",
            Current = true,
            KeepAspect = Camera3D.KeepAspectEnum.Height,
            Far = CameraFarDistance,
        };
        _resetCamera = camera;
        ApplyCamera(_resetCamera);
        viewport.AddChild(_camera);
        _lightingPass = CharacterShadows.CreateLight();
        viewport.AddChild(_lightingPass);
        _lighting.Source.Changed += ApplyShadowLight;
        ApplyShadowLight();

        var output = new TextureRect
        {
            Name = "Models",
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = viewport.GetTexture(),
        };
        AddChild(output);
        output.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public override void _Ready()
    {
        _motion.Sample(0);
    }

    public override void _Process(double delta)
    {
        if (ProcessInterruption(delta))
        {
            return;
        }

        TickEncounterAudio(delta);
        TickPreferenceHearts(delta);
        if (_ending || _paused)
        {
            return;
        }

        _elapsed += delta * _speed;
        if (_style is { Category: < (int)EncounterStyleCategory.CaressClimax })
        {
            SampleLoop(delta);
        }
        else
        {
            _motion.Sample(_elapsed);
        }

        UpdateEndingSequence();
    }

    private bool TryPosition(EncounterStyle style)
    {
        return ChangePosition(style, _swapped, true);
    }

    private bool TrySwapRoles()
    {
        if (_style is not { } style)
        {
            return false;
        }

        bool swapped = !_swapped;
        if (!ChangePosition(style, swapped, false))
        {
            return false;
        }

        _swapped = !_swapped;

        return true;
    }

    private bool ChangePosition(EncounterStyle style, bool swapped, bool record)
    {
        if (_ending || _finishing)
        {
            return false;
        }

        CameraPose? camera;
        int[] sequence;
        try
        {
            string cameraName = $"cam_{style.Stem}.icf";
            camera = LoadCamera(cameraName);
            sequence = style.Category >= (int)EncounterStyleCategory.CaressClimax ? EncounterStyle.LoadMotionSlots("【絶頂】") : [];
            int? slot = sequence.Length > 0 ? sequence[0] : null;
            _motion.StartPosition(style, slot, swapRoles: swapped);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string message = $"Could not load encounter position '{style.Stem}'. {error.Message}";
            GD.PushWarning(message);

            return false;
        }

        var previousStyle = _style;
        _style = style;
        _elapsed = 0;
        ResetLoopVariation();
        float yaw = Mathf.DegToRad(style.YawDegrees);
        var basis = new Basis(Vector3.Up, yaw);
        _stage.Transform = new Transform3D(basis, style.Placement);
        _motion.Sample(0);
        ApplyBodyVisibility();
        if (camera is { } pose)
        {
            _resetCamera = pose;
            if (GameSettings.Instance.GetValue("system", "auto_reset_camera").AsBool())
            {
                ApplyCamera(pose);
            }
        }
        string? prop = EncounterProps.ForStyle(_request.Room, style.Fields[StylePropColumn]);
        SetProp(prop);
        if (record)
        {
            bool complete = style.Category < (int)EncounterStyleCategory.CaressClimax;
            Session.RecordStyle(style, _motion.InitiatorIsPrimary, complete: complete);
        }

        if (sequence.Length > 0)
        {
            BeginEndingSequence(sequence);
        }

        RefreshPreferenceHearts();
        EncounterAudioPositionChanged(previousStyle, style);
        PositionChanged?.Invoke(style, _motion.InitiatorIsPrimary);

        return true;
    }

    private bool TryWardrobe(EncounterWardrobeControl control)
    {
        var state = _motion.WardrobeState(control);
        if (_ending || _finishing || !state.Visible || !state.Enabled)
        {
            return false;
        }

        try
        {
            _motion.ChangeWardrobe(control);
            _motion.Sample(_elapsed);

            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string message = $"Could not load encounter wardrobe variation. {error.Message}";
            GD.PushWarning(message);

            return false;
        }
    }

    private void ApplyCamera(CameraPose pose)
    {
        _cameraPose = pose;
        var basis = Basis.FromEuler(pose.Angles);
        var origin = pose.Target + basis.Z * pose.Dolly;
        _camera.Transform = new Transform3D(basis, origin);
        _camera.Fov = pose.Fov;
    }

    private void ApplyBodyVisibility()
    {
        var settings = GameSettings.Instance;
        bool playerVisible = settings.GetValue("system", "show_current_character").AsBool();
        bool partnerVisible = settings.GetValue("system", "show_partner").AsBool();
        _motion.Initiator.Visible = _request.InitiatorSeat == _playerSeat ? playerVisible : partnerVisible;
        _motion.Recipient.Visible = _request.RecipientSeat == _playerSeat ? playerVisible : partnerVisible;
    }

    private void SetProp(string? member)
    {
        if (!GameSettings.Instance.GetValue("system", "show_3d_objects").AsBool())
        {
            member = null;
        }

        if (member == _propMember)
        {
            return;
        }

        try
        {
            // 493BB0 loads a new prop's authored XL matrices. It is not rotated
            // with the actors until the next explicit 483870 update.
            _lighting.Prop.Reset();
            Node3D? prop = member is null ? null : EncounterProps.Build(member, _lighting.PropBinding);
            _prop?.Hide();
            _prop?.QueueFree();
            _prop = prop;
            _propMember = member;
            if (prop is not null)
            {
                _stage.AddChild(prop);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string message = $"Could not load encounter prop '{member}'. {error.Message}";
            GD.PushWarning(message);
        }
    }

    private void AddEndButton(Texture2D art)
    {
        float y = FrameSize.Y - EndButtonInset - art.GetHeight();
        _endButton = new TextureButton
        {
            Name = "End",
            AccessibilityName = "End",
            TextureNormal = art,
            Position = new Vector2(EndButtonInset, y),
        };
        AddChild(_endButton);
        _endButton.Pressed += () =>
        {
            if (_ending || _finishing)
            {
                return;
            }

            _ending = true;
            StopEncounterAudio();
            _endButton.Disabled = true;
            EndRequested?.Invoke();
        };
    }
}
