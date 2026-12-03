using AAReborn.Characters;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Formats.Mmd;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Ui.Mmd;

public sealed partial class MmdPlayer : PanelContainer
{
    public enum Layer { Body, Camera, Lips, Expression, Gaze, Audio }

    internal event Action? Closed;
    private readonly CharacterPreview _preview = new() { LightingProfile = 0, EditorInput = true, FitViewportToControl = true, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
    private readonly HSlider _timeline = new() { Step = 0, MaxValue = 0, Editable = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Button _play = new() { Text = "Play", Disabled = true };
    private readonly CheckButton _useCamera = new() { Text = "VMD camera", Disabled = true };
    private static readonly string[] MotionFilters = ["*.vmd;MMD motion"];
    private readonly FileDialog _files = new() { Access = FileDialog.AccessEnum.Filesystem, FileMode = FileDialog.FileModeEnum.OpenFile, Exclusive = true, UseNativeDialog = OS.HasFeature("android") };
    private readonly Label _status = new() { TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _time = new();
    private readonly Dictionary<Layer, Button> _loadButtons = [];
    private CharacterModel.MotionRig? _rig;
    private MmdFaceMotion? _face;
    private MmdBodyMotion? _body;
    private VmdMotion.CameraTrack? _cameraTrack;
    private Camera3D _manualCamera = null!;
    private Camera3D _authoredCamera = null!;
    private MmdCameraMotion _cameraMotion = null!;
    private Layer _requestedLayer;
    private double _frame;
    private int _displayedFrame = -1;
    private bool _playing;
    private bool _dragging;

    public override void _Ready()
    {
        // Pose the character before its secondary-physics nodes run.
        ProcessPhysicsPriority = -20;
        SetPhysicsProcess(false);
        AddChild(_soundtrack);
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var layout = new VBoxContainer();
        AddChild(layout);
        var files = new HFlowContainer();
        layout.AddChild(files);
        var back = new Button { Text = "Back to Creator" };
        files.AddChild(back);
        back.Pressed += () => Closed?.Invoke();
        foreach (Layer layer in Enum.GetValues<Layer>())
        {
            var button = new Button { Text = $"Load {layer.ToString().ToLowerInvariant()}" };
            files.AddChild(button);
            _loadButtons.Add(layer, button);
            button.Pressed += () => PickFile(layer);
        }
        files.AddChild(_useCamera);
        _useCamera.Toggled += SwitchCamera;
        _preview.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _preview.StretchMode = TextureRect.StretchModeEnum.Scale;
        layout.AddChild(_preview);
        var transport = new HBoxContainer();
        layout.AddChild(transport);
        transport.AddChild(_play);
        _play.Pressed += TogglePlayback;
        var restart = new Button { Text = "Restart" };
        transport.AddChild(restart);
        restart.Pressed += () => SeekFrame(0);
        transport.AddChild(_timeline);
        _timeline.AccessibilityName = "Motion timeline";
        _timeline.ValueChanged += SeekFrame;
        _timeline.DragStarted += BeginDrag;
        _timeline.DragEnded += FinishDrag;
        transport.AddChild(_time);
        layout.AddChild(_status);
        AddChild(_files);
        _files.FileSelected += LoadSelected;
        RefreshFrameDisplay();
    }

    internal void ShowCharacter(RosterMember member, int useCase, CharacterModel.EncounterOutfit? outfit)
    {
        try
        {
            _rig = _preview.DisplayMotionRig(member, useCase, outfit, MmdFaceMotion.NativeShapes);
            _face = new MmdFaceMotion(_rig.Face, _rig.FaceAnimation);
            var viewport = _rig.Body.GetViewport();
            _manualCamera = viewport.GetCamera3D();
            _authoredCamera = new Camera3D { Name = "MmdCamera", Near = _manualCamera.Near, Far = _manualCamera.Far };
            viewport.AddChild(_authoredCamera);
            _cameraMotion = new(_authoredCamera, MmdBodyMotion.TranslationScale(_rig.Body));
        }
        catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException)
        {
            _status.Text = $"Could not load the character. {error.Message}";
            foreach (var button in _loadButtons.Values)
                button.Disabled = true;
        }
    }

    public override void _Input(InputEvent input)
    {
        if (!_files.Visible && input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
        {
            GetViewport().SetInputAsHandled();
            Closed?.Invoke();
        }
    }

    private void PickFile(Layer layer)
    {
        _requestedLayer = layer;
        _files.Filters = layer == Layer.Audio ? AudioFilters : MotionFilters;
        _files.Title = layer == Layer.Audio ? "Load audio" : $"Load {layer.ToString().ToLowerInvariant()} VMD";
        _files.PopupCenteredRatio();
    }

    private void LoadSelected(string path)
    {
        LoadLayer(_requestedLayer, path);
    }

    public bool LoadLayer(Layer layer, string path)
    {
        if (_rig is null || _face is null)
            return false;

        try
        {
            using var stream = OS.HasFeature("android") && path.StartsWith("content://", StringComparison.Ordinal) ? AndroidDocuments.OpenSelectedFile(path) : File.OpenRead(path);
            string fileName = Path.GetFileName(path);
            if (layer == Layer.Audio)
                LoadSoundtrack(stream, fileName);
            else
                BindMotion(layer, VmdMotion.Read(stream));

            int faceEnd = Math.Max(_face.LipLastFrame, Math.Max(_face.ExpressionLastFrame, _face.GazeLastFrame));
            _timeline.MaxValue = Math.Max(Math.Max(_audioEndFrame, faceEnd), Math.Max(_body?.LastFrame ?? 0, _cameraTrack?.LastFrame ?? 0));
            _timeline.Editable = _timeline.MaxValue > 0;
            _play.Disabled = !_timeline.Editable;
            _loadButtons[layer].TooltipText = path;
            _status.Text = $"{layer} · {fileName}";
            if (layer == Layer.Body || _frame > _timeline.MaxValue)
                SeekFrame(_frame);
            else
            {
                ApplyPose(false);
                if (layer == Layer.Audio)
                    SyncSoundtrack();
                RefreshFrameDisplay();
            }

            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            _status.Text = $"Could not load {layer.ToString().ToLowerInvariant()}. {error.Message}";
            return false;
        }
    }

    private void BindMotion(Layer layer, VmdMotion motion)
    {
        switch (layer)
        {
            case Layer.Body:
                var body = new MmdBodyMotion(_rig!.Body, motion);
                if (body.BoundTrackCount == 0)
                    throw new InvalidDataException("No supported body tracks.");
                _body = body;
                break;
            case Layer.Camera:
                _cameraTrack = motion.Camera ?? throw new InvalidDataException("No camera keys.");
                _useCamera.Disabled = false;
                _useCamera.ButtonPressed = true;
                break;
            case Layer.Lips:
                if (!_face!.BindLip(motion))
                    throw new InvalidDataException("No supported lip tracks for this face.");
                break;
            case Layer.Expression:
                if (!_face!.BindExpression(motion))
                    throw new InvalidDataException("No supported expression tracks for this face.");
                break;
            case Layer.Gaze:
                if (!_face!.BindGaze(motion))
                    throw new InvalidDataException("No supported eye tracks for this face.");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(layer));
        }
    }

    private void SwitchCamera(bool authored)
    {
        if (authored)
            _authoredCamera.MakeCurrent();
        else
            _manualCamera.MakeCurrent();

        _preview.MouseFilter = authored ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop;
        if (authored && _cameraTrack is not null)
            _cameraMotion.Apply(_cameraTrack.Sample((float)_frame));
    }

    private void TogglePlayback()
    {
        if (!_playing && _frame >= _timeline.MaxValue)
            SeekFrame(0);

        SetPlaying(!_playing);
    }

    private void SetPlaying(bool playing)
    {
        _playing = playing;
        _play.Text = playing ? "Pause" : "Play";
        SetPhysicsProcess(playing);
        _rig?.Skirt?.SetRunning(playing && !_dragging && _body is not null);
        SyncSoundtrack();
    }

    private void BeginDrag()
    {
        _dragging = true;
        _rig?.Skirt?.SetRunning(false);
        _soundtrack.Stop();
    }

    private void FinishDrag(bool changed)
    {
        _dragging = false;
        _rig?.Skirt?.SetRunning(_playing && _body is not null);
        if (changed)
            SeekFrame(_timeline.Value);
        else
            SyncSoundtrack();
    }

    public void SeekFrame(double frame)
    {
        _frame = Math.Clamp(frame, 0, _timeline.MaxValue);
        if (_rig is not null && _body is not null && !_dragging)
            _rig.Physics.RebuildForPose(ApplySeekPose);
        else
            ApplySeekPose();

        if (_body is not null && _rig?.Skirt is { } skirt)
        {
            skirt.ResetPose(!_dragging);
            skirt.SetRunning(!_dragging && _playing);
        }
        if (!_dragging)
            SyncSoundtrack();
        RefreshFrameDisplay();
    }

    private void ApplySeekPose()
    {
        ApplyPose(!_dragging);
        if (_body is not null)
            _rig!.ResetSprings();
    }

    private void ApplyPose(bool reset)
    {
        float frame = (float)_frame;
        if (_body is not null)
        {
            _body.Apply(frame);
            _rig!.MoveHead(reset);
        }
        _face?.Apply(frame);
        if (_useCamera.ButtonPressed && _cameraTrack is not null)
            _cameraMotion.Apply(_cameraTrack.Sample(frame));
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_dragging)
            return;

        double nextFrame = _frame < _audioEndFrame && _soundtrack.Playing ? SoundtrackFrame() : _frame + delta * VmdMotion.FramesPerSecond;
        _frame = Math.Min(nextFrame, _timeline.MaxValue);
        ApplyPose(false);
        RefreshFrameDisplay();
        if (_frame >= _timeline.MaxValue)
        {
            if (_body is not null)
                _rig?.Skirt?.FinishPlayback();
            SetPlaying(false);
        }
    }

    private void RefreshFrameDisplay()
    {
        _timeline.SetValueNoSignal(_frame);
        int frame = (int)_frame;
        if (_displayedFrame == frame)
            return;

        _displayedFrame = frame;
        _time.Text = $"Frame {frame}";
    }
}
