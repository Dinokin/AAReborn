using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const int SecondsPerMinute = 60;

    private readonly HSlider _scrubber = new()
    {
        Name = "PerformanceFrame",
        Step = 0,
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        SizeFlagsVertical = SizeFlags.ShrinkCenter,
        AccessibilityName = "Playback position"
    };

    private readonly Label _timecode = new()
    {
        TooltipText = "Elapsed time",
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Right
    };

    private readonly PanelContainer _transport = new()
    {
        Name = "PlayerControls",
        Visible = false
    };

    private int _displayedTenth = -1;
    private Button _play = null!, _cameraView = null!, _music = null!;

    private void InitializePlayer()
    {
        ProcessPriority = -20;
        AddChild(_soundtrack);
        _stage.AddChild(_performanceCamera);
        _performanceCameraId = _performanceCamera.GetInstanceId();
        _stage.AddChild(_pelvisSupport);
        _pelvisSupportId = _pelvisSupport.GetInstanceId();
        _stage.AddChild(_cameraSightline);
        _cameraSightlineId = _cameraSightline.GetInstanceId();
        _stage.AddChild(_cameraFloorProbe);
        _cameraFloorProbeId = _cameraFloorProbe.GetInstanceId();
        _stage.AddChild(_focusMarkers);
    }

    private void BuildPlayerControls()
    {
        _transport.VisibilityChanged += DisplayFrame;
        _editorUi.AddChild(_transport);
        var stack = new VBoxContainer();
        _transport.AddChild(stack);
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", CreatorScreen.PanelHorizontalMargin);
        stack.AddChild(header);
        header.AddChild(_timeInput);
        _timeInput.ValueChanged += ChangeTime;
        header.AddChild(_timecode);
        var controls = new HBoxContainer();
        stack.AddChild(controls);
        CreatorScreen.ToolbarAction(controls, "Reset", "restart", () => SeekPerformance(0));
        _play = CreatorScreen.ToolbarAction(controls, "Play", "play", TogglePerformance);
        _play.Name = "PlayPerformance";
        CreatorScreen.ToolbarAction(controls, "Stop", "stop", () => StopPerformance());
        _music = CreatorScreen.ToolbarAction(controls, "Music", "music_2", ApplySequenceVolume);
        _music.ToggleMode = true;
        _music.Flat = false;
        _music.SetPressedNoSignal(true);
        _cameraView = CreatorScreen.ToolbarAction(controls, "Camera", "photo", ToggleCamera);
        _cameraView.ToggleMode = true;
        _cameraView.Flat = false;
        stack.AddChild(_scrubber);
        _scrubber.ValueChanged += SeekPerformance;
        _scrubber.DragStarted += BeginScrub;
        _scrubber.DragEnded += EndScrub;

        void ToggleCamera()
        {
            WatchPerformance(_cameraView.ButtonPressed);
        }
    }

    private void ApplySequenceVolume()
    {
        _soundtrack.VolumeLinear = _music.ButtonPressed ? Mathf.DbToLinear(GameSettings.Instance.ChannelVolumeDb("bgm")) : 0;
    }

    private void SetAvoidObstructions(bool enabled)
    {
        if (_performance is not null)
            ChangePerformance(_performance with
            {
                AvoidObstructions = enabled
            });
    }

    private void SetCharacterRelativeCamera(bool enabled)
    {
        if (_performance is not null && SoloCameraActor is not null)
            ChangePerformance(_performance with
            {
                CharacterRelativeCamera = enabled
            });
    }

    private void BeginScrub()
    {
        _scrubbing = true;
        SetDancePhysics();
        _soundtrack.Stop();
    }

    private void EndScrub(bool changed)
    {
        _scrubbing = false;
        SeekPerformance(_scrubber.Value);
    }

    private void RefreshTransport()
    {
        _play.Icon = CreatorIcons.Get(_playing ? "pause" : "play");
        _play.AccessibilityName = _play.TooltipText = _playing ? "Pause" : "Play";
        _play.Disabled = _lastFrame <= 0;
        _cleanPlay.Visible = !_play.Disabled;
        _cleanPlay.Icon = _play.Icon;
        _cleanPlay.AccessibilityName = _cleanPlay.TooltipText = _play.TooltipText;
        _scrubber.Editable = !_play.Disabled;
        _cameraView.Disabled = CameraTrack is null;
        _music.Disabled = _soundtrack.Stream is null;

        double limit = double.IsPositiveInfinity(_lastFrame) ? Math.Max(_frame, _playback.Duration * VmdMotion.FramesPerSecond) : _lastFrame;

        if (_scrubber.Value > limit)
            _scrubber.SetValueNoSignal(limit);

        _scrubber.MaxValue = limit;
        _displayedTenth = -1;
        DisplayFrame();
    }

    private void DisplayFrame()
    {
        if (double.IsPositiveInfinity(_lastFrame) && _frame > _scrubber.MaxValue)
            _scrubber.MaxValue = _frame + VmdMotion.FramesPerSecond * SecondsPerMinute;

        _scrubber.SetValueNoSignal(_frame);

        if (!_transport.IsVisibleInTree())
            return;

        if (!_timeInput.GetLineEdit().HasFocus())
            _timeInput.SetValueNoSignal(Seconds);

        var tenths = (int)(Seconds * 10);

        if (_displayedTenth == tenths)
            return;

        _displayedTenth = tenths;
        _timecode.Text = double.IsPositiveInfinity(_lastFrame) ? $"{tenths / 600}:{tenths / 10 % SecondsPerMinute:00}.{tenths % 10} / ∞" : $"{tenths / 600}:{tenths / 10 % SecondsPerMinute:00}.{tenths % 10} / {_lastFrame / VmdMotion.FramesPerSecond:0.##}s";
    }

    private void PickTrack(Guid target, PerformanceTrack track)
    {
        string[] filters = track == PerformanceTrack.Audio ? [PoserTrackAsset.SupportsMp3 ? "*.wav,*.ogg,*.mp3 ; Soundtrack" : "*.wav,*.ogg ; Soundtrack"] : ["*.vmd ; MMD motion"];
        PickFile(track == PerformanceTrack.Audio ? "Choose soundtrack" : $"Choose {track.ToString().ToLowerInvariant()} motion", filters, path => AssignTrack(target, track, path));
    }

    private void ClearTrack(Guid owner, PerformanceTrack track)
    {
        if (_performance is not { } current)
            return;

        PoserPerformance next = current.WithSource(owner, track, "");
        ChangePerformance(next.HasTracks ? next : null);
    }

    private void PlayerInspector(PoserPerformance performance)
    {
        ToggleField("Loop playback", Sequence.Loop, loop => SetPlayback(Sequence with
        {
            Loop = loop
        }));

        Number("Speed", Sequence.Speed, SpeedRange, speed => SetPlayback(Sequence with
        {
            Speed = speed
        }));

        ToggleField("Exact duration", Sequence.Duration > 0, SetExact);

        if (Sequence.Duration > 0)
            Number("Duration (s)", Sequence.Duration, SecondsRange with
            {
                Minimum = .001
            }, duration => SetPlayback(Sequence with
            {
                Duration = duration
            }));

        SectionTitle("Animated items");

        if (performance.Performers.Count == 0)
            Wrapped("Select a character or object and add motion in the Inspector.");

        foreach ((Guid id, PoserPerformerTracks tracks) in performance.Performers)
        {
            if (_byId.TryGetValue(id, out SceneEntry? entry))
                ToggleField(entry.Item.Name, tracks.Enabled, enabled => SetTracks(id, tracks with
                {
                    Enabled = enabled
                }));
        }

        SectionTitle("Scene");
        TrackField(Guid.Empty, PerformanceTrack.Audio, performance.Audio);
        TrackField(Guid.Empty, PerformanceTrack.Camera, performance.CameraMotion);

        if (performance.CameraMotion.Length == 0)
            return;

        var cameraOptions = new VBoxContainer();
        _properties.AddChild(cameraOptions);

        var avoid = new CheckBox
        {
            Text = "Avoid obstructions",
            ButtonPressed = performance.AvoidObstructions,
            TooltipText = "Move the camera in front of scenery that blocks animated characters."
        };

        cameraOptions.AddChild(avoid);
        avoid.Toggled += SetAvoidObstructions;
        bool canUseCharacterRelative = SoloCameraActor is not null;

        var relative = new CheckBox
        {
            Text = "Character-relative",
            ButtonPressed = canUseCharacterRelative && performance.CharacterRelativeCamera,
            Disabled = !canUseCharacterRelative,
            TooltipText = "Use the character's placement as the camera origin. Available in scenes with one character."
        };

        cameraOptions.AddChild(relative);
        relative.Toggled += SetCharacterRelativeCamera;
        CameraFocusInspector(performance);

        void SetPlayback(PoserSequence sequence)
        {
            ChangePerformance(performance with
            {
                Sequence = sequence
            });
        }

        void SetExact(bool exact)
        {
            double duration = _playback.Duration > 0 ? Math.Min(SecondsRange.Maximum, _playback.Duration) : 1;

            SetPlayback(Sequence with
            {
                Duration = exact ? duration : 0
            });
        }
    }

    private void TrackField(Guid performer, PerformanceTrack track, string source)
    {
        string label = track switch
        {
            PerformanceTrack.Body => "Motion",
            PerformanceTrack.Camera => "Camera motion",
            PerformanceTrack.Audio => "Soundtrack",
            PerformanceTrack.Lips or PerformanceTrack.Expression or PerformanceTrack.Gaze => track.ToString(),
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };

        var row = new HBoxContainer();
        _properties.AddChild(row);

        var choose = new Button
        {
            Text = source.Length == 0 ? $"{label}…" : $"{label} · {Path.GetFileName(source)}",
            TooltipText = source,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        row.AddChild(choose);
        choose.Pressed += () => PickTrack(performer, track);

        if (source.Length == 0)
            return;

        var remove = new Button
        {
            Text = "×",
            TooltipText = $"Remove {label.ToLowerInvariant()}"
        };

        row.AddChild(remove);
        remove.Pressed += () => ClearTrack(performer, track);

        if (_playback.Sources.Error(performer, track) is { } error)
            Wrapped(error);
    }
}