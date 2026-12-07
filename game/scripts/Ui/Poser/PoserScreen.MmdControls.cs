using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly PanelContainer _transport = new() { Name = "PerformanceTimeline", Visible = false };
    private readonly Label _performerName = new() { TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly Button _play = new() { Name = "PlayPerformance" };
    private readonly Button _cameraView = new() { Text = "Camera view", ToggleMode = true };
    private readonly CheckBox _avoidObstructions = new() { Text = "Avoid obstructions", TooltipText = "Move the MMD camera in front of scenery that blocks the performer." };
    private readonly Button _music = new() { Text = "Soundtrack…", CustomMinimumSize = new(100, 0), TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly HSlider _scrubber = new() { Name = "PerformanceFrame", Step = 0, SizeFlagsHorizontal = SizeFlags.ExpandFill, AccessibilityName = "Dance frame" };
    private readonly Label _timecode = new() { TooltipText = "Time and VMD frame" };
    private int _displayedFrame = -1;

    private void BuildPerformanceTimeline()
    {
        ProcessPhysicsPriority = -20;
        SetPhysicsProcess(false);
        AddChild(_soundtrack);
        _stage.AddChild(_performanceCamera);
        _stage.AddChild(_pelvisSupport);
        _stage.AddChild(_cameraSightline);
        AddChild(_transport);
        _transport.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
        _transport.GrowVertical = GrowDirection.Begin;
        _transport.OffsetLeft = CreatorScreen.FloatingInset;
        _transport.OffsetBottom = -CreatorScreen.FloatingInset;
        var stack = new VBoxContainer();
        _transport.AddChild(stack);
        var header = new HBoxContainer();
        stack.AddChild(header);
        header.AddChild(_performerName);
        header.AddChild(_music);
        _music.Pressed += PickMusic;
        var clearMusic = new Button { Name = "RemoveSoundtrack", Text = "×", TooltipText = "Remove soundtrack" };
        header.AddChild(clearMusic);
        clearMusic.Pressed += () => ClearTrack(PerformanceTrack.Audio);
        header.AddChild(_cameraView);
        _cameraView.Toggled += WatchPerformance;
        header.AddChild(_avoidObstructions);
        _avoidObstructions.Toggled += SetAvoidObstructions;
        var controls = new HBoxContainer();
        stack.AddChild(controls);
        var restart = new Button { Text = "↤", TooltipText = "Restart", AccessibilityName = "Restart performance" };
        controls.AddChild(restart);
        restart.Pressed += () => SeekPerformance(0);
        controls.AddChild(_play);
        _play.Pressed += TogglePerformance;
        var stop = new Button { Text = "Stop", TooltipText = "Restore the authored pose" };
        controls.AddChild(stop);
        stop.Pressed += () => StopPerformance();
        controls.AddChild(_scrubber);
        controls.AddChild(_timecode);
        _scrubber.ValueChanged += SeekPerformance;
        _scrubber.DragStarted += BeginScrub;
        _scrubber.DragEnded += EndScrub;
        Resized += LayoutTransport;
        LayoutTransport();

        void PickMusic()
        {
            if (_performance is not null)
                PickTrack(_performance.Performer, PerformanceTrack.Audio);
        }
    }

    private void LayoutTransport()
    {
        _transport.OffsetRight = Mathf.Clamp(Size.X - EditorInspector.ContentWidth - 36, 350, 680);
    }

    private void SetAvoidObstructions(bool enabled)
    {
        if (_performance is not null)
            ChangePerformance(_performance with { AvoidObstructions = enabled });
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
        _transport.Visible = _performance is not null;
        _status.OffsetBottom = -CreatorScreen.FloatingInset - (_transport.Visible ? _transport.Size.Y + PanelGap : 0);
        _status.ResetSize();
        if (_performance is null)
            return;
        var entry = _byId.GetValueOrDefault(_performance.Performer);
        _performerName.Text = entry?.Item.Name ?? "Performer";
        _play.Text = _playing ? "Pause" : "Play";
        _play.Disabled = entry?.Visual is not PoserCharacter || _lastFrame <= 0;
        _scrubber.Editable = !_play.Disabled;
        _cameraView.Disabled = CameraTrack is null;
        _avoidObstructions.Disabled = CameraTrack is null;
        _avoidObstructions.SetPressedNoSignal(_performance.AvoidObstructions);
        _music.Text = _performance.Audio.Length == 0 ? "Soundtrack…" : Path.GetFileName(_performance.Audio);
        _music.TooltipText = _trackErrors.GetValueOrDefault(PerformanceTrack.Audio, _performance.Audio);
        if (_trackErrors.ContainsKey(PerformanceTrack.Audio))
            _music.Text = "Relink soundtrack…";
        _music.GetParent().GetNode<Button>("RemoveSoundtrack").Visible = _performance.Audio.Length != 0;
        _scrubber.SetValueNoSignal(Math.Min(_frame, _lastFrame));
        _scrubber.MaxValue = _lastFrame;
        _displayedFrame = -1;
        DisplayFrame();
    }

    private void DisplayFrame()
    {
        _scrubber.SetValueNoSignal(_frame);
        int frame = (int)_frame;
        if (_displayedFrame == frame)
            return;
        _displayedFrame = frame;
        int seconds = frame / VmdMotion.FramesPerSecond;
        _timecode.Text = $"{seconds / 60}:{seconds % 60:00} · {frame}";
    }

    private void PickTrack(Guid target, PerformanceTrack track)
    {
        string[] filters = track == PerformanceTrack.Audio
            ? [PoserTrackAsset.SupportsMp3 ? "*.wav,*.ogg,*.mp3 ; Soundtrack" : "*.wav,*.ogg ; Soundtrack"]
            : ["*.vmd ; MMD motion"];
        PickFile(track == PerformanceTrack.Audio ? "Choose soundtrack" : $"Choose {track.ToString().ToLowerInvariant()} motion", filters, path => AssignTrack(target, track, path));
    }

    private void ClearTrack(PerformanceTrack track)
    {
        if (_performance is not { } current)
            return;
        var next = current.WithSource(track, "");
        if (track == PerformanceTrack.Camera)
            next = next with { Camera = Guid.Empty };
        if (track == PerformanceTrack.Body)
            StopPerformance();
        ChangePerformance(PerformanceTracks.Any(slot => next.Source(slot).Length != 0) ? next : null);
    }

    private void MotionInspector(PoserItem item)
    {
        var settings = _performance;
        if (item.Kind == PoserItemKind.Camera)
        {
            if (settings is not null)
                TrackField(PerformanceTrack.Camera, settings.Camera == item.Id ? settings.CameraMotion : "");
            return;
        }
        bool performer = settings?.Performer == item.Id;
        TrackField(PerformanceTrack.Body, performer ? settings!.Body : "");
        if (!performer)
            return;

        var menu = new MenuButton { Text = "Add facial track…" };
        foreach (var track in PerformanceTracks)
        {
            if (track is not (PerformanceTrack.Lips or PerformanceTrack.Expression or PerformanceTrack.Gaze))
                continue;
            if (settings!.Source(track).Length == 0)
                menu.GetPopup().AddItem(track.ToString(), (int)track);
            else
                TrackField(track, settings.Source(track));
        }
        if (menu.GetPopup().ItemCount != 0)
        {
            _properties.AddChild(menu);
            menu.GetPopup().IdPressed += id => PickTrack(item.Id, (PerformanceTrack)id);
        }
        else
            menu.Free();

        void TrackField(PerformanceTrack track, string source)
        {
            string label = track switch
            {
                PerformanceTrack.Body => "Dance motion",
                PerformanceTrack.Camera => "Camera motion",
                _ => track.ToString()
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
            choose.Pressed += () => PickTrack(item.Id, track);
            if (source.Length == 0)
                return;
            var remove = new Button { Text = "×", TooltipText = $"Remove {label.ToLowerInvariant()}" };
            row.AddChild(remove);
            remove.Pressed += () => ClearTrack(track);
            if (_trackErrors.TryGetValue(track, out var error))
                Wrapped(error);
        }
    }
}
