using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly RayCast3D _pelvisSupport = new()
    {
        Enabled = false,
        ExcludeParent = false,
        CollisionMask = PoserObjectPhysics.ObjectLayer
    };

    private readonly Camera3D _performanceCamera = new()
    {
        Name = "PerformanceCamera",
        Far = PoserItem.CameraFarDistance,
        CullMask = CameraCullMask
    };

    private readonly AudioStreamPlayer _soundtrack = new();
    private double _frame, _lastFrame;
    private ulong _pelvisSupportId;
    private PoserPerformance? _performance;
    private bool _playing, _scrubbing, _watchCamera;
    private bool _heldPerformance;
    private bool AnimationRunning => _playing && !_scrubbing && !_capturing && _frame < _lastFrame;
    private VmdMotion.CameraTrack? CameraTrack => _playback.Sources.Camera;

    private void AssignTrack(Guid owner, PerformanceTrack track, string path)
    {
        PoserPerformance next = _performance ?? new PoserPerformance();
        PoserTrackAsset asset = _playback.Sources.LoadTrack(track, path, next.Source(owner, track) == path);

        if (track == PerformanceTrack.Camera && next.CameraScale == 0)
            next = next with
            {
                CameraScale = InitialCameraScale()
            };

        if (owner != Guid.Empty)
        {
            SceneEntry entry = _byId[owner];
            MotionBinding.ValidateFace((PoserCharacter)entry.Visual!, entry.Item, track, asset);
        }

        PoserAssetSource.RememberPick(path);
        ChangePerformance(next.WithSource(owner, track, path), asset);
    }

    private float InitialCameraScale()
    {
        foreach (Performer performer in _playback.Performers.Values)
        {
            if (performer.Eligible && performer.Entry.Visual is PoserCharacter actor)
                return MmdBodyMotion.TranslationScale(actor.Rig);
        }

        foreach (SceneEntry entry in _sceneCharacters)
        {
            if (entry.Visual is PoserCharacter actor && entry.Pivot.IsVisibleInTree())
                return MmdBodyMotion.TranslationScale(actor.Rig);
        }

        return 1;
    }

    private void ChangePerformance(PoserPerformance? next, PoserTrackAsset? picked = null)
    {
        if (next == _performance && picked is null)
            return;

        PlaylistSchedule? schedule = null;

        try
        {
            if (next is not null)
                next = CaptureCameraFocusReferences(next);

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
            SceneEntry item = _byId[conflict.Item];
            SceneEntry partner = Partner(blocked.Link, item)!;
            var other = 0;

            foreach (SequenceClip candidate in next.Performers[partner.Item.Id].Clips)
            {
                other++;

                if (candidate.Link == blocked.Link)
                    break;
            }

            Notice($"Conflicting order at {item.Item.Name} entry {conflict.Index + 1} and {partner.Item.Name} entry {other}. Keep linked entries in the same order.");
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
        _clearance.Frame = double.NaN;
        _playback.Sources.SyncScene(next, picked);

        if (_soundtrack.Stream != _playback.Sources.Sound)
            _soundtrack.Stream = _playback.Sources.Sound;

        _playback.Prepare(next, schedule, _byId, Notice);

        if (stills is not null)
            foreach (PoserItem still in stills)
                UpdateEntry(_byId[still.Id], still);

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

            HoldPhysics(true);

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
                        replacement.SequenceRig.Physics.Secondary.Runtime?.Hold(true);

                    RefreshPerformanceCamera();

                    return;
                }
            }
        }

        if (_previewing)
            SampleScene(true);
    }

    private void HoldPhysics(bool held, List<PoserCharacter>? changed = null)
    {
        foreach (SceneEntry entry in _sceneCharacters)
        {
            if (entry.Visual is not PoserCharacter actor || (held && !actor.BodyDriven && entry.Item.Pose.PhysicsPaused))
                continue;

            if (actor.SequenceRig.Physics.Secondary.Runtime is { } runtime && runtime.Held != held)
            {
                runtime.Hold(held);
                changed?.Add(actor);
            }
        }
    }

    private void StopPerformance(bool restore = true)
    {
        _cancelFaceDrag?.Invoke();

        if (_heldPerformance)
            HoldPhysics(false);

        _heldPerformance = false;
        _resumeAfterCapture = false;
        ResetPlayers(restore);
        StopProps();
        _playing = false;
        _scrubbing = false;
        _frame = 0;
        _clearance.Frame = double.NaN;
        _soundtrack.Stop();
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
            HoldPhysics(false);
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
        _soundtrack.Stop();
        _heldPerformance = true;
        HoldPhysics(true);
        RefreshPoseTools();
        RefreshTransport();
    }

    private void SetDancePhysics()
    {
        if (_heldPerformance)
            HoldPhysics(false);

        _heldPerformance = false;
        bool advance = AnimationRunning;

        if (advance)
            PreparePropColliders();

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
        _clearance.Frame = double.NaN;
        SetDancePhysics();
        SampleScene(true, starting);
        SyncMusic();
        DisplayFrame();
    }

    private void RefreshPoseTools()
    {
        if (Inspected?.Player is not null)
            RefreshInspector();
    }

    private void RefreshPerformanceCamera()
    {
        if (_watchCamera && CameraTrack is not null)
            EvaluateMotionCamera();

        PresentCameraFocusPoints();
    }

    private void WatchPerformance(bool authored, bool restore = false)
    {
        _watchCamera = authored && CameraTrack is not null;

        if (_watchCamera)
        {
            EndInteraction();
            if (!restore)
                _clearance.Frame = double.NaN;
            RefreshPerformanceCamera();
            _performanceCamera.MakeCurrent();
        }
        else
        {
            _editor.MakeCurrent();
        }

        _cameraView.SetPressedNoSignal(_watchCamera);
        PresentCameraFocusPoints(true);
    }

    private sealed record PerformanceEdit(PoserPerformance? Previous, PoserPerformance? Next) : SceneEdit(-1, null, null);
}