using System.Buffers.Binary;
using Godot;

public partial class EncounterScreen : Control
{
    private static readonly Vector2I FrameSize = new(1280, 720);
    private const int EndButtonInset = 10;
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
    internal event Action<EncounterStyle>? PositionChanged;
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
            bool initiatorFirst = (request.InitiatorSeat == playerSeat) == ((session.RouteFlags & 0x80000) == 0);
            lightingState = new EncounterLighting(period, initiatorFirst);
            motion = EncounterMotion.Build(
                initiator,
                recipient,
                request.Route,
                initiatorLighting: lightingState.InitiatorBinding,
                recipientLighting: lightingState.RecipientBinding);
            string member = FormattableString.Invariant($"cam_intro_{motion.IntroCameraId:00}.icf");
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
        screen.SetProp(EncounterProps.ForIntro(request.Room, motion.IntroCameraId));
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

        Span<float> values = stackalloc float[8];
        if (bytes.Length < values.Length * sizeof(float))
        {
            throw new InvalidDataException($"The original encounter camera '{member}' is truncated.");
        }

        for (int index = 0; index < values.Length; index++)
        {
            values[index] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(index * sizeof(float)));
            if (!float.IsFinite(values[index]))
            {
                throw new InvalidDataException($"The original encounter camera '{member}' has invalid coordinates.");
            }
        }
        if (values[4] is <= 0 or >= Mathf.Pi)
        {
            throw new InvalidDataException($"The original encounter camera '{member}' has an invalid field of view.");
        }

        // 0x5B41E0 composes the local Z dolly, yaw/pitch/roll and scene anchor.
        return new(
            new Vector3(values[0], values[1], values[2]),
            new Vector3(values[5], values[6], values[7]),
            values[3],
            Mathf.RadToDeg(values[4]));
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
            Far = 200,
        };
        ApplyCamera(_resetCamera = camera);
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
        if (_style is { Category: < 5 })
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
        if (_style is not { } style || !ChangePosition(style, !_swapped, false))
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
            camera = LoadCamera($"cam_{style.Stem}.icf");
            sequence = style.Category >= 5 ? EncounterStyle.LoadMotionSlots("【絶頂】") : [];
            _motion.StartPosition(style, sequence.Length > 0 ? sequence[0] : null, swapRoles: swapped);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            GD.PushWarning($"Could not load encounter position '{style.Stem}'. {error.Message}");

            return false;
        }

        var previousStyle = _style;
        _style = style;
        _elapsed = 0;
        ResetLoopVariation();
        _stage.Transform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(style.YawDegrees)), style.Placement);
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
        SetProp(EncounterProps.ForStyle(_request.Room, style.Fields[23]));
        if (record)
        {
            Session.RecordStyle(style, _motion.InitiatorIsPrimary, complete: style.Category < 5);
        }

        if (sequence.Length > 0)
        {
            BeginEndingSequence(sequence);
        }

        RefreshPreferenceHearts();
        EncounterAudioPositionChanged(previousStyle, style);
        PositionChanged?.Invoke(style);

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
            GD.PushWarning($"Could not load encounter wardrobe variation. {error.Message}");

            return false;
        }
    }

    private void ApplyCamera(CameraPose pose)
    {
        _cameraPose = pose;
        var basis = Basis.FromEuler(pose.Angles);
        _camera.Transform = new Transform3D(basis, pose.Target + basis.Z * pose.Dolly);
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
            GD.PushWarning($"Could not load encounter prop '{member}'. {error.Message}");
        }
    }

    private void AddEndButton(Texture2D art)
    {
        _endButton = new TextureButton
        {
            Name = "End",
            AccessibilityName = "End",
            TextureNormal = art,
            Position = new Vector2(EndButtonInset, FrameSize.Y - EndButtonInset - art.GetHeight()),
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
