using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Motion;
using AAReborn.Rendering.Poser.Playback;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private double _frame, _lastFrame;
    private bool _heldPerformance;
    private PoserPerformance? _performance;
    private bool _playing;
    private bool _scrubbing;

    private bool AnimationRunning => _playing && !_scrubbing && !_capturing && _frame < _lastFrame;

    private void ChangePerformance(PoserPerformance? next, PoserTrackAsset? picked = null)
    {
        if (next == _performance && picked is null)
            return;

        PlaylistSchedule? schedule = null;

        try
        {
            if (next is not null)
                next = PoserMotionCamera.CaptureCameraFocusReferences(next, _scene.Items);

            if (next is not null && next.Performers != _performance?.Performers)
            {
                foreach (PoserPerformerTracks tracks in next.Performers.Values)
                    tracks.ValidateSources();

                schedule = new PlaylistSchedule(next);
            }
        }
        catch (PlaylistConflict conflict)
        {
            SequenceClip blocked = next!.Performers[conflict.Item].Clips[conflict.Index];
            SceneEntry item = _scene.Items[conflict.Item];
            PoserPerformance.LinkedClip partner = next.Partner(blocked.Link, conflict.Item)!.Value;
            Notice($"Conflicting order at {item.Item.Name} entry {conflict.Index + 1} and {_scene.Items[partner.Actor].Item.Name} entry {partner.Index + 1}. Keep linked entries in the same order.");
            RefreshInspector();

            return;
        }
        catch (InvalidDataException error)
        {
            Notice(error.Message);
            RefreshInspector();

            return;
        }

        if (next != _performance)
            Record(new PerformanceEdit(_performance, next));

        ApplyPerformance(next, picked, schedule);
    }

    private void ApplyPerformance(PoserPerformance? next, PoserTrackAsset? picked = null, PlaylistSchedule? schedule = null, IReadOnlyList<PoserItem>? stills = null)
    {
        _cancelFaceDrag?.Invoke();

        if (picked is null &&
            _performance is { } previous &&
            next is not null &&
            previous ==
            next with
            {
                Sequence = previous.Sequence
            })
        {
            _performance = next;
            UpdateEndpoint();

            if (_previewing)
                SeekPerformance(_frame);

            RefreshTransport();
            RefreshInspector();
            RefreshHistory();

            return;
        }

        bool preview = _previewing;
        _previewing = false;

        if (next is not null && schedule is null)
            schedule = next.Performers == _performance?.Performers ? _playback.Schedule : new PlaylistSchedule(next);

        _performance = next;
        _motionCamera.Clearance.Frame = double.NaN;
        _playback.Sources.SyncScene(next, picked);

        if (_clock.Soundtrack.Stream != _playback.Sources.Sound)
            _clock.Soundtrack.Stream = _playback.Sources.Sound;

        _playback.Prepare(next, schedule, _scene.Items, Notice);

        if (stills is not null)
            foreach (PoserItem still in stills)
                UpdateEntry(_scene.Items[still.Id], still);

        UpdateEndpoint();

        if (_watchCamera && CameraTrack is null)
            WatchPerformance(false);

        if (preview && next is not null && _heldPerformance && stills is not null)
        {
            _previewing = true;

            foreach (PoserItem still in stills)
            {
                if (!_playback.Performers.TryGetValue(still.Id, out Performer? changed) || !changed.Eligible)
                    continue;

                changed.Bind(_playback.Sources, Notice);

                if (changed.Bindings.Length != 0)
                    _playback.Resample(changed, _frame >= _lastFrame);
            }

            _scene.HoldPhysics(true);

            RefreshInspector();
            DisplayFrame();
        }
        else if (preview && next is not null)
        {
            SeekPerformance(_frame);
        }
        else
        {
            SyncMusic();
            RefreshInspector();
        }

        RefreshFocusMarkers();
        RefreshPerformanceCamera();
        RefreshTransport();
        RefreshHistory();
    }

    private void UpdateEndpoint()
    {
        bool continuous = Sequence.Duration == 0 && !Sequence.Loop && _playback.OpenEnded;
        _lastFrame = continuous ? double.PositiveInfinity : (Sequence.Duration > 0 ? Sequence.Duration : _playback.Duration) * VmdMotion.FramesPerSecond;
        _frame = Math.Min(_frame, _lastFrame);

        if (_frame >= _lastFrame)
            _playing = false;
    }

    private void RefreshPerformanceBranch(SceneEntry branch, PoserItem previous, bool newVisual)
    {
        if (!_playback.Performers.TryGetValue(branch.Item.Id, out Performer? player))
            return;

        if (newVisual || previous.Pose != branch.Item.Pose)
        {
            if (newVisual && branch.Visual is PoserCharacter actor)
            {
                player.BindCamera(actor.Rig);
                player.NeedsRebind = true;
            }

            if (_previewing)
            {
                player.Release(!newVisual);
                player.Bind(_playback.Sources, Notice);
                UpdateEndpoint();

                if (player.Actor is { } active)
                    active.SetPlaybackPhysics((AnimationRunning || _heldPerformance) && active.BodyDriven && player.Eligible);

                if (_heldPerformance || newVisual)
                {
                    if (player.Bindings.Length != 0)
                        _playback.Resample(player, _frame >= _lastFrame);

                    if (_heldPerformance && player.Actor is { BodyDriven: true } replacement && player.Eligible)
                        replacement.HoldPhysics(true);

                    RefreshPerformanceCamera();

                    return;
                }
            }
        }

        if (_previewing)
            SampleScene(true);
    }

    private void StopPerformance(bool restore = true)
    {
        _cancelFaceDrag?.Invoke();

        if (_heldPerformance)
            _scene.HoldPhysics(false);

        _heldPerformance = false;
        _resumeAfterCapture = false;
        ResetPlayers(restore);
        _scene.StopProps();
        _playing = false;
        _scrubbing = false;
        _frame = 0;
        _motionCamera.Clearance.Frame = double.NaN;
        _clock.Soundtrack.Stop();
        WatchPerformance(false);

        PresentCameraFocusPoints();
        RefreshTransport();
        RefreshInspector();
    }

    private void TogglePerformance()
    {
        if (_lastFrame <= 0)
            return;

        if (_playing)
        {
            FinishPerformance();

            return;
        }

        bool start = !_previewing;
        _playing = true;

        if (_heldPerformance && _previewing && _frame < _lastFrame)
        {
            _heldPerformance = false;
            _scene.HoldPhysics(false);
            SyncMusic();
        }
        else
        {
            SeekPerformance(_frame >= _lastFrame ? 0 : _frame);
        }

        if (!start)
            RefreshPoseTools();
        else if (CameraTrack is not null)
            WatchPerformance(true);

        RefreshTransport();
    }

    private void FinishPerformance()
    {
        _playing = false;
        _clock.Soundtrack.Stop();
        _heldPerformance = true;
        _scene.HoldPhysics(true);
        RefreshPoseTools();
        RefreshTransport();
    }

    private void SetPlaybackPhysics()
    {
        if (_heldPerformance)
            _scene.HoldPhysics(false);

        _heldPerformance = false;
        bool advance = AnimationRunning;

        if (advance)
            _scene.PreparePropColliders();

        _playback.SetPhysics(advance);
    }

    private void SeekPerformance(double frame)
    {
        _cancelFaceDrag?.Invoke();

        if (_performance is null)
            return;

        bool starting = !_previewing;

        if (starting)
        {
            _previewing = true;

            foreach (Performer player in _playback.Performers.Values)
                player.Bind(_playback.Sources, Notice);

            UpdateEndpoint();
        }

        _frame = Math.Clamp(frame, 0, _lastFrame);
        _motionCamera.Clearance.Frame = double.NaN;
        SetPlaybackPhysics();
        SampleScene(true, starting);
        SyncMusic();
        DisplayFrame();
    }

    private void RefreshPoseTools()
    {
        if (Inspected?.Player is not null)
            RefreshInspector();
    }

    private void InitializePlayer()
    {
        ProcessPriority = -20;
        AddChild(_clock.Soundtrack);
        _stage.AddChild(_performanceCamera);
        _scene.AddSupportProbe();
        _motionCamera = new PoserMotionCamera(_stage, _performanceCamera, _playback);
        _stage.AddChild(_focusMarkers);
    }

    private sealed record PerformanceEdit(PoserPerformance? Previous, PoserPerformance? Next) : SceneEdit(-1, null, null);
}