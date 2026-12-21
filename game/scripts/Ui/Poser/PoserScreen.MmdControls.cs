using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly PerformanceTrack[] FacialTracks = [PerformanceTrack.Lips, PerformanceTrack.Expression, PerformanceTrack.Gaze];

    private readonly Label _performerName = new()
    {
        TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        VerticalAlignment = VerticalAlignment.Center
    };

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
        Name = "PerformanceTimeline",
        Visible = false
    };

    private int _displayedTenth = -1;
    private Button _play = null!, _cameraView = null!, _music = null!;

    private void BuildPerformanceTimeline()
    {
        ProcessPhysicsPriority = -20;
        SetPhysicsProcess(false);
        AddChild(_soundtrack);
        _stage.AddChild(_performanceCamera);
        _stage.AddChild(_pelvisSupport);
        _stage.AddChild(_cameraSightline);
        _stage.AddChild(_cameraFloorProbe);
        _stage.AddChild(_focusMarkers);
        _editorUi.AddChild(_transport);
        _transport.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
        _transport.GrowVertical = GrowDirection.Begin;
        _transport.OffsetLeft = CreatorScreen.FloatingInset;
        _transport.OffsetBottom = -CreatorScreen.FloatingInset;
        var stack = new VBoxContainer();
        _transport.AddChild(stack);
        var header = new HBoxContainer();
        stack.AddChild(header);
        header.AddChild(_performerName);
        header.AddChild(_timecode);
        _music = CreatorScreen.ToolbarAction(header, "Music", "music", ToggleMusic);
        _music.ToggleMode = true;
        _music.Flat = false;
        _music.SetPressedNoSignal(true);
        _cameraView = CreatorScreen.ToolbarAction(header, "Camera", "photo", ToggleCamera);
        _cameraView.ToggleMode = true;
        _cameraView.Flat = false;
        CreatorScreen.ToolbarAction(header, "Sequence settings", "settings", OpenPlayerInspector);
        var controls = new HBoxContainer();
        stack.AddChild(controls);
        CreatorScreen.ToolbarAction(controls, "Reset", "restart", () => SeekPerformance(0));
        _play = CreatorScreen.ToolbarAction(controls, "Play", "play", TogglePerformance);
        _play.Name = "PlayPerformance";
        CreatorScreen.ToolbarAction(controls, "Stop", "stop", () => StopPerformance());
        controls.AddChild(_scrubber);
        BuildTrackOverview(stack);
        BuildRangeControls(stack);
        _scrubber.ValueChanged += SeekPerformance;
        _scrubber.DragStarted += BeginScrub;
        _scrubber.DragEnded += EndScrub;
        Resized += LayoutTransport;
        LayoutTransport();

        void ToggleMusic()
        {
            SetMusicEnabled(_music.ButtonPressed);
            ApplySequenceVolume();
        }

        void ToggleCamera()
        {
            WatchPerformance(_cameraView.ButtonPressed);
        }
    }

    private void SetMusicEnabled(bool enabled)
    {
        if (enabled)
            _soundtrack.VolumeDb = GameSettings.Instance.ChannelVolumeDb("bgm");
        else
            _soundtrack.VolumeLinear = 0;
    }

    private void OpenPlayerInspector()
    {
        EndInteraction();
        Select(null, InspectorPanel.MmdPlayer);
    }

    private void LayoutTransport()
    {
        _transport.OffsetRight = Mathf.Clamp(Size.X - EditorInspector.ContentWidth - 36, 350, 680);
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

    private void PositionSequenceNotice()
    {
        _status.OffsetBottom = -CreatorScreen.FloatingInset - (_transport.Visible ? _transport.Size.Y + PanelGap : 0);
        _status.ResetSize();
    }

    private void RefreshTransport()
    {
        _transport.Visible = _performance is not null;
        PositionSequenceNotice();

        if (_performance is null)
        {
            _rangeToggle.SetPressedNoSignal(false);
            _rangeIn.Value = 0;
            _rangeOut.Value = 0;
            _cleanPlay.Hide();
            _assignments.Clear();

            return;
        }

        _performerName.Text = _performance.Performers.Count == 1 ? _byId.GetValueOrDefault(_performance.Performers.Keys.First())?.Item.Name ?? "Sequence" : "Sequence";
        _play.Icon = CreatorIcons.Get(_playing ? "pause" : "play");
        _play.AccessibilityName = _play.TooltipText = _playing ? "Pause" : "Play";
        _play.Disabled = _lastFrame <= 0;
        _cleanPlay.Visible = !_play.Disabled;
        _cleanPlay.Icon = _play.Icon;
        _cleanPlay.AccessibilityName = _cleanPlay.TooltipText = _play.TooltipText;
        _scrubber.Editable = !_play.Disabled;
        _cameraView.Disabled = CameraTrack is null && !_hasCuts;
        _music.Disabled = _soundtrack.Stream is null;
        _scrubber.SetValueNoSignal(Math.Min(_frame, _lastFrame));
        _scrubber.MaxValue = _lastFrame;
        bool followEnd = _rangeOut.Value == _rangeOut.MaxValue || _rangeOut.Value == 0;
        _rangeIn.MaxValue = _lastFrame;
        _rangeOut.MaxValue = _lastFrame;

        if (followEnd)
            _rangeOut.Value = _lastFrame;

        if (_rangeIn.Value >= _rangeOut.Value)
        {
            _rangeToggle.SetPressedNoSignal(false);
            _rangeIn.Value = 0;
            _rangeOut.Value = _lastFrame;
        }

        RefreshTrackOverview();
        _displayedTenth = -1;
        DisplayFrame();
    }

    private void DisplayFrame()
    {
        _scrubber.SetValueNoSignal(_frame);

        if (_overview.Visible)
            _marker.Position = new Vector2(TimelineX(Seconds), 0);

        if (_timeInput is not null && !_timeInput.GetLineEdit().HasFocus())
            _timeInput.SetValueNoSignal(Seconds);

        var tenths = (int)(Seconds * 10);

        if (_displayedTenth == tenths)
            return;

        _displayedTenth = tenths;
        _timecode.Text = $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10} / {_lastFrame / VmdMotion.FramesPerSecond:0.##}s";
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
        TrackField(Guid.Empty, PerformanceTrack.Audio, performance.Audio);
        TrackField(Guid.Empty, PerformanceTrack.Camera, performance.CameraMotion);
        var cameraOptions = new HBoxContainer();
        _properties.AddChild(cameraOptions);

        var avoid = new CheckBox
        {
            Text = "Avoid obstructions",
            ButtonPressed = performance.AvoidObstructions,
            TooltipText = "Move the MMD camera in front of scenery that blocks visible MMD performers."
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
    }

    private void MotionInspector(PoserItem item)
    {
        PoserPerformerTracks? settings = _performance?.Performers.GetValueOrDefault(item.Id);
        TrackField(item.Id, PerformanceTrack.Body, settings?.Body ?? "");

        var canAddTrack = false;

        foreach (PerformanceTrack track in FacialTracks)
        {
            if (string.IsNullOrEmpty(settings?.Source(track)))
                canAddTrack = true;
            else
                TrackField(item.Id, track, settings!.Source(track));
        }

        if (_performers.TryGetValue(item.Id, out Performer? performer))
            foreach (string status in performer.Coverage)
                Wrapped(status);

        if (!canAddTrack)
            return;

        var addTrack = new Button
        {
            Text = "Add facial track…",
            Flat = true
        };

        _properties.AddChild(addTrack);
        addTrack.Pressed += OpenFacialTracks;

        void OpenFacialTracks()
        {
            foreach (PerformanceTrack track in FacialTracks)
            {
                if (!string.IsNullOrEmpty(settings?.Source(track)))
                    continue;

                MenuAction(_facialTrackActions, track.ToString(), Choose);

                void Choose()
                {
                    CloseHierarchyMenu();
                    PickTrack(item.Id, track);
                }
            }

            OpenMenu(_facialTrackActions, addTrack.GlobalPosition + new Vector2(0, addTrack.Size.Y), addTrack);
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

        if (_trackErrors.TryGetValue(new TrackSlot(performer, track), out string? error))
            Wrapped(error);
    }
}