using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private sealed record PerformanceEdit(PoserPerformance? Previous, PoserPerformance? Next) : SceneEdit(-1, null, null);
    private static readonly PerformanceTrack[] PerformanceTracks = Enum.GetValues<PerformanceTrack>();
    private readonly Dictionary<PerformanceTrack, PoserTrackAsset> _tracks = [];
    private readonly Dictionary<PerformanceTrack, string> _trackErrors = [];
    private readonly AudioStreamPlayer _soundtrack = new();
    private readonly RayCast3D _pelvisSupport = new() { Enabled = false, ExcludeParent = false, CollisionMask = PoserObjectPhysics.ObjectLayer };
    private readonly Camera3D _performanceCamera = new() { Name = "PerformanceCamera", Far = PoserItem.CameraFarDistance, CullMask = CameraCullMask };
    private PoserPerformance? _performance;
    private MmdBodyMotion? _dance;
    private MmdFaceMotion? _danceFace;
    private PoserCharacter? _dancer;
    private double _frame, _lastFrame, _lastMotionFrame, _soundLength, _outputLatency;
    private double _soundFrameRate;
    private const double ClockResponseSeconds = 0.10;
    private const double ClockResyncSeconds = 0.5;
    private float _cameraScale;
    private bool _playing, _scrubbing, _watchCamera;
    private bool _resetOnPlay;
    private bool AnimationRunning => _playing && !_scrubbing && !_capturing && _frame < _lastMotionFrame;
    private VmdMotion.CameraTrack? CameraTrack => _tracks.GetValueOrDefault(PerformanceTrack.Camera)?.Motion?.Camera;

    private void AssignTrack(Guid owner, PerformanceTrack track, string path)
    {
        var next = _performance ?? new(owner);
        if (track == PerformanceTrack.Body && next.Performer != owner)
            next = next with { Performer = owner, Lips = "", Expression = "", Gaze = "" };
        if (track == PerformanceTrack.Camera)
            next = next with { Camera = owner };
        next = next.WithSource(track, path);
        var asset = LoadTrack(track, path, _performance?.Source(track) == path);
        if (!_byId.TryGetValue(next.Performer, out var entry) || entry.Visual is not PoserCharacter actor)
            throw new InvalidDataException("Relink the performer first.");

        if (track is PerformanceTrack.Body or PerformanceTrack.Expression or PerformanceTrack.Lips or PerformanceTrack.Gaze)
        {
            var candidate = actor.MotionRig is null ? PoserCharacter.Create(actor.Document, entry.Item, _characterLighting!, true) : null;
            try
            {
                var rig = (candidate ?? actor).MotionRig!;
                if (track == PerformanceTrack.Body)
                    BindBody(rig, asset.Motion!);
                else
                    BindFace(new(rig.Face, rig.FaceAnimation, entry.Item.Pose.Face), track, asset.Motion!);
                PoserAssetSource.RememberPick(path);
                if (candidate is not null)
                {
                    StopPerformance(restore: next.Performer != _performance?.Performer);
                    InstallVisual(entry, candidate);
                    _dancer = candidate;
                    candidate = null;
                }
            }
            finally
            {
                candidate?.Free();
            }
        }
        else
            PoserAssetSource.RememberPick(path);

        var previous = _performance;
        if (previous != next)
            Record(new PerformanceEdit(previous, next));
        ApplyPerformance(next, track, asset);
    }

    private PoserTrackAsset LoadTrack(PerformanceTrack track, string path, bool reload = false)
    {
        if (track != PerformanceTrack.Audio && !reload)
        {
            foreach (var loaded in _tracks.Values)
            {
                if (loaded.Source != path || loaded.Motion is null)
                    continue;
                if (track == PerformanceTrack.Camera && loaded.Motion.Camera is null)
                    throw new InvalidDataException("The VMD contains no camera keys.");

                return loaded;
            }
        }
        return PoserTrackAsset.Load(track, path);
    }

    private static MmdBodyMotion BindBody(CharacterModel.MotionRig rig, VmdMotion motion)
    {
        var body = new MmdBodyMotion(rig.Body, motion);
        if (body.BoundTrackCount == 0)
            throw new InvalidDataException("No supported body tracks in this VMD.");

        return body;
    }

    private static void BindFace(MmdFaceMotion face, PerformanceTrack track, VmdMotion motion)
    {
        bool bound = track switch
        {
            PerformanceTrack.Lips => face.BindLip(motion),
            PerformanceTrack.Expression => face.BindExpression(motion),
            PerformanceTrack.Gaze => face.BindGaze(motion),
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
        if (!bound)
            throw new InvalidDataException($"No supported {track.ToString().ToLowerInvariant()} tracks for this face.");
    }

    private void ChangePerformance(PoserPerformance? next)
    {
        if (_performance == next)
            return;

        Record(new PerformanceEdit(_performance, next));
        ApplyPerformance(next);
    }

    private void ApplyPerformance(PoserPerformance? next, PerformanceTrack? replaced = null, PoserTrackAsset? picked = null)
    {
        var previous = _performance;
        if (previous?.Performer != next?.Performer && _dancer is not null && _dancer != VisualFor(next?.Performer ?? Guid.Empty))
            StopPerformance();
        _performance = next;
        if (_cameraOnlyColliders && (next?.AvoidObstructions != true || next.CameraMotion.Length == 0))
            StopProps();
        if (previous?.AvoidObstructions != next?.AvoidObstructions || previous?.Camera != next?.Camera || previous?.CameraMotion != next?.CameraMotion || replaced == PerformanceTrack.Camera)
            _cameraSightlineFrame = double.NaN;
        bool bodyChanged = previous?.Body != next?.Body || replaced == PerformanceTrack.Body;
        bool audioChanged = previous?.Audio != next?.Audio || replaced == PerformanceTrack.Audio;
        bool faceChanged = previous?.Lips != next?.Lips || previous?.Expression != next?.Expression || previous?.Gaze != next?.Gaze || replaced is PerformanceTrack.Lips or PerformanceTrack.Expression or PerformanceTrack.Gaze;
        foreach (var track in PerformanceTracks)
        {
            string source = next?.Source(track) ?? "";
            if (replaced == track && picked is not null)
            {
                _tracks[track] = picked;
                _trackErrors.Remove(track);
                continue;
            }
            if (_tracks.TryGetValue(track, out var loaded) && loaded.Source == source)
                continue;
            _tracks.Remove(track);
            _trackErrors.Remove(track);
            if (source.Length == 0)
                continue;
            try
            {
                _tracks[track] = LoadTrack(track, source);
            }
            catch (Exception error) when (IsFileError(error))
            {
                _trackErrors[track] = error.Message;
            }
        }
        if (audioChanged)
        {
            _soundtrack.Stream = _tracks.GetValueOrDefault(PerformanceTrack.Audio)?.Sound;
            _soundLength = (_soundtrack.Stream?.GetLength() ?? 0) * VmdMotion.FramesPerSecond;
        }
        if (_dancer is not null)
        {
            if (bodyChanged || faceChanged || _danceFace is null)
                BindDancer(bodyChanged || _danceFace is null, faceChanged || _danceFace is null);
        }
        UpdateDuration();
        if (_dancer is not null && (bodyChanged || _frame > _lastFrame))
            SeekPerformance(_frame);
        else
        {
            ApplyPerformanceFrame(false);
            if (audioChanged)
                SyncMusic();
        }
        if (CameraTrack is null)
            WatchPerformance(false);
        else if (_watchCamera && previous?.Camera != next?.Camera)
            WatchPerformance(true);
        RefreshTransport();
        RefreshInspector();
        RefreshHistory();
    }

    private void BindDancer(bool body, bool face)
    {
        var rig = _dancer!.MotionRig!;
        _cameraScale = MmdBodyMotion.TranslationScale(rig.Body);
        BindCameraSightlines(rig.Body);
        if (body)
        {
            rig.Body.ResetBonePoses();
            _dance = null;
            if (_tracks.GetValueOrDefault(PerformanceTrack.Body)?.Motion is { } motion)
            {
                try
                {
                    _dance = BindBody(rig, motion);
                    _trackErrors.Remove(PerformanceTrack.Body);
                }
                catch (InvalidDataException error)
                {
                    _trackErrors[PerformanceTrack.Body] = error.Message;
                }
            }
            if (_dance is null)
                _dancer.ApplyStillBody(_byId[_performance!.Performer].Item.Pose);
        }
        if (face)
        {
            _danceFace?.Release();
            _danceFace = new(rig.Face, rig.FaceAnimation, _byId[_performance!.Performer].Item.Pose.Face);
            foreach (var track in PerformanceTracks)
            {
                if (track is not (PerformanceTrack.Lips or PerformanceTrack.Expression or PerformanceTrack.Gaze) || _tracks.GetValueOrDefault(track)?.Motion is not { } facialMotion)
                    continue;
                try
                {
                    BindFace(_danceFace, track, facialMotion);
                    _trackErrors.Remove(track);
                }
                catch (InvalidDataException error)
                {
                    _trackErrors[track] = error.Message;
                }
            }
        }
        SetDancePhysics();
    }

    private void UpdateDuration()
    {
        _lastMotionFrame = CameraTrack?.LastFrame ?? 0;
        foreach (var track in PerformanceTracks)
        {
            if (track is PerformanceTrack.Camera or PerformanceTrack.Audio || _trackErrors.ContainsKey(track))
                continue;
            double end = _dancer is null ? _tracks.GetValueOrDefault(track)?.Motion?.LastFrame ?? 0 : track switch
            {
                PerformanceTrack.Body => _dance?.LastFrame ?? 0,
                PerformanceTrack.Lips => _danceFace?.LipLastFrame ?? 0,
                PerformanceTrack.Expression => _danceFace?.ExpressionLastFrame ?? 0,
                PerformanceTrack.Gaze => _danceFace?.GazeLastFrame ?? 0,
                _ => throw new ArgumentOutOfRangeException(nameof(track))
            };
            _lastMotionFrame = Math.Max(_lastMotionFrame, end);
        }
        _lastFrame = Math.Max(_soundLength, _lastMotionFrame);
        SetDancePhysics();
    }

    private bool ActivatePerformance()
    {
        if (_dancer is not null)
            return true;
        if (_performance is null || !_byId.TryGetValue(_performance.Performer, out var entry) || entry.Visual is not PoserCharacter actor)
            return false;

        _dancer = PoserCharacter.Create(actor.Document, entry.Item, _characterLighting!, true);
        InstallVisual(entry, _dancer);
        BindDancer(true, true);
        UpdateDuration();
        SamplePerformanceSeek();
        RefreshInspector();
        return true;
    }

    private void StopPerformance(bool restore = true)
    {
        StopProps();
        _playing = false;
        _scrubbing = false;
        _frame = 0;
        _cameraSightlineFrame = double.NaN;
        _soundtrack.Stop();
        SetPhysicsProcess(false);
        WatchPerformance(false);
        var dancer = _dancer;
        _dancer = null;
        _dance = null;
        _danceFace = null;
        if (restore && dancer is not null && _performance is not null && _byId.TryGetValue(_performance.Performer, out var entry) && entry.Visual == dancer)
            InstallVisual(entry, BuildCharacter(entry.Item, dancer.Document));

        RefreshTransport();
        RefreshInspector();
    }

    private void TogglePerformance()
    {
        if (!ActivatePerformance())
            return;
        if (!_playing && _frame >= _lastFrame)
            SeekPerformance(0);
        _playing = !_playing;
        SetPhysicsProcess(_playing);
        SetDancePhysics();
        if (AnimationRunning && _resetOnPlay)
            ResetDanceSimulation();
        SyncMusic();
        RefreshTransport();
    }

    private void SetDancePhysics()
    {
        bool advance = AnimationRunning;
        SetPropPlayback(advance);
        if (_dancer?.MotionRig is not { } rig)
            return;
        _dancer.ProcessMode = advance ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        foreach (var skirt in rig.Skirts)
        {
            skirt.StageCollisionMask = PoserObjectPhysics.ObjectLayer;
            skirt.SetRunning(advance);
        }
    }

    private void SeekPerformance(double frame)
    {
        if (!ActivatePerformance())
            return;
        _frame = Math.Clamp(frame, 0, _lastFrame);
        ResetPropPositions();
        SamplePerformanceSeek();
        SyncMusic();
        DisplayFrame();
    }

    private void SamplePerformanceSeek()
    {
        _cameraSightlineFrame = double.NaN;
        SetDancePhysics();
        if (AnimationRunning)
            ResetDanceSimulation();
        else
        {
            _resetOnPlay = true;
            if (_scrubbing)
                ApplyPerformanceFrame(false);
            else
                ResetDancePose();
            foreach (var skirt in _dancer!.MotionRig!.Skirts)
                skirt.ResetPose();
        }
    }

    private void ResetDancePose()
    {
        var rig = _dancer!.MotionRig!;
        if (_dance is null)
            _dancer.ApplyStillBody(_byId[_performance!.Performer].Item.Pose);
        else
            rig.Body.ResetBonePoses();
        ApplyPerformanceFrame(true);
        rig.ResetSprings();
        _dancer.ResetAccessoryMotion();
    }

    private void ResetDanceSimulation()
    {
        var rig = _dancer!.MotionRig!;
        // Bind the rigid bodies and joint frames to the sampled pose after they have entered the active physics space.
        rig.Physics.RebuildForPose(ResetDancePose);
        foreach (var skirt in rig.Skirts)
            skirt.ResetPose();
        _resetOnPlay = false;
    }

    private void ApplyPerformanceFrame(bool reset)
    {
        if (_dancer?.MotionRig is not { } rig)
            return;
        if (_dance is not null)
        {
            _dance.Apply((float)_frame, _propsActive && !_cameraOnlyColliders ? _pelvisSupport : null);
            rig.MoveHead(reset);
        }
        _danceFace?.Apply((float)_frame);
        if (_watchCamera)
            EvaluateMotionCamera(_performanceCamera);
        if (_previewImage is not null)
        {
            if (_selected?.Item.Id == _performance?.Camera)
                EvaluateMotionCamera(_shotCamera);
            if (!_playing || reset)
                _previewPending = true;
        }
    }

    private bool EvaluateMotionCamera(Camera3D camera)
    {
        if (_dancer is null || CameraTrack is not { } track)
            return false;

        MmdCameraMotion.Apply(camera, track.Sample((float)_frame), _cameraScale, _dancer.GlobalTransform);
        if (_performance!.AvoidObstructions)
            AvoidCameraObstructions(camera, track);
        return true;
    }

    private void WatchPerformance(bool authored)
    {
        _watchCamera = authored && _performance is not null && CameraTrack is not null && ActivatePerformance();
        if (_watchCamera)
        {
            EndInteraction();
            ApplyCameraLens(_performanceCamera, _byId[_performance!.Camera].Item);
            EvaluateMotionCamera(_performanceCamera);
            _performanceCamera.MakeCurrent();
        }
        else
            _editor.MakeCurrent();
        _cameraView.SetPressedNoSignal(_watchCamera);
    }

    private void SyncMusic()
    {
        _soundtrack.Stop();
        if (!_playing || _scrubbing || _capturing || _frame >= _soundLength || _soundtrack.Stream is null)
            return;

        _soundtrack.VolumeDb = GameSettings.Instance.ChannelVolumeDb("bgm");
        _outputLatency = AudioServer.GetOutputLatency();
        _soundFrameRate = VmdMotion.FramesPerSecond;
        _soundtrack.Play((float)(_frame / VmdMotion.FramesPerSecond));
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_playing || _scrubbing || _capturing)
            return;

        double next = _frame + delta * VmdMotion.FramesPerSecond;
        bool discontinuity = false;
        CopyPropTransforms();
        if (_frame < _soundLength && _soundtrack.Playing)
        {
            double audible = _soundtrack.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix() - _outputLatency;
            double clock = Math.Clamp(audible * VmdMotion.FramesPerSecond, 0, _soundLength);
            next = _frame + delta * _soundFrameRate;
            double error = clock - next;
            discontinuity = error > ClockResyncSeconds * VmdMotion.FramesPerSecond;
            if (discontinuity)
            {
                next = clock;
                _soundFrameRate = VmdMotion.FramesPerSecond;
            }
            else
            {
                // Follow the audio clock's phase and rate without passing its block-sized jumps into the springs.
                double response = 1 - Math.Exp(-delta / ClockResponseSeconds);
                next += response * error;
                _soundFrameRate = Math.Clamp(_soundFrameRate + response * response * error / (4 * delta), 0, VmdMotion.FramesPerSecond * Engine.MaxPhysicsStepsPerFrame);
            }
            next = Math.Clamp(next, _frame, _soundLength);
        }
        _frame = Math.Min(next, _lastFrame);
        if (discontinuity)
            ResetDanceSimulation();
        else
            ApplyPerformanceFrame(false);
        if (_propsRunning && _frame >= _lastMotionFrame)
        {
            foreach (var skirt in _dancer!.MotionRig!.Skirts)
                if (skirt.CanProcess() && skirt.IsPhysicsProcessing())
                    skirt.FinishPlayback();
            SetDancePhysics();
        }
        if (_frame >= _lastFrame)
            TogglePerformance();
        DisplayFrame();
    }
}
