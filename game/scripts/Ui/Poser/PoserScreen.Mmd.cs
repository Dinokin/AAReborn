using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using Godot;
using PerformanceAction = AAReborn.Characters.Rendering.Shared.NativeSequence.PerformanceAction;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly TrackSlot CameraSlot = new(Guid.Empty, PerformanceTrack.Camera);
    private static readonly TrackSlot AudioSlot = new(Guid.Empty, PerformanceTrack.Audio);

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

    private readonly Dictionary<Guid, Performer> _performers = [];
    private readonly AudioStreamPlayer _soundtrack = new();
    private readonly Dictionary<TrackSlot, string> _trackErrors = [];
    private readonly Dictionary<TrackSlot, PoserTrackAsset> _tracks = [];
    private Performer? _pausedFacePreview;
    private PoserPerformance? _performance;
    private bool _playing, _scrubbing, _watchCamera;
    private double _soundLength;
    private double _lastFrame => _clock.End;
    private double _frame => _clock.Frame;
    private bool AnimationRunning => _playing && !_scrubbing && !_capturing && _clock.MotionActive;
    private VmdMotion.CameraTrack? CameraTrack => _tracks.GetValueOrDefault(CameraSlot)?.Motion?.Camera;

    private void AssignTrack(Guid owner, PerformanceTrack track, string path)
    {
        PoserPerformance next = _performance ?? new PoserPerformance();
        var slot = new TrackSlot(owner, track);
        PoserTrackAsset asset = LoadTrack(slot, path, next.Source(owner, track) == path);

        if (slot == CameraSlot && next.CameraScale == 0)
        {
            foreach (Performer performer in _performers.Values)
            {
                if (!performer.Eligible || performer.Entry.Visual is not PoserCharacter actor)
                    continue;

                next = next with
                {
                    CameraScale = MmdBodyMotion.TranslationScale(actor.Rig)
                };

                break;
            }

            if (next.CameraScale == 0)
                foreach (SceneEntry target in _byId.Values)
                {
                    if (target.Visual is not PoserCharacter actor || !target.Pivot.IsVisibleInTree())
                        continue;

                    next = next with
                    {
                        CameraScale = MmdBodyMotion.TranslationScale(actor.Rig)
                    };

                    break;
                }

            if (next.CameraScale == 0)
                next = next with
                {
                    CameraScale = 1
                };
        }

        if (owner != Guid.Empty)
        {
            SceneEntry entry = _byId[owner];

            if (entry.Visual is not PoserCharacter actor)
                throw new InvalidDataException("Relink the performer first.");

            PoserCharacter? candidate = actor.MotionRig is null ? PoserCharacter.Create(actor.Document, entry.Item, _characterLighting!, true) : null;

            try
            {
                CharacterModel.MotionRig rig = (candidate ?? actor).MotionRig!;
                var lookup = new MmdTrackLookup(asset.Motion!);

                if (track == PerformanceTrack.Body)
                    BindBody(rig, lookup);
                else
                    BindFace(new MmdFaceMotion(rig.Face, rig.FaceAnimation, entry.Item.Pose.Face, rig), track, lookup);

                PoserAssetSource.RememberPick(path);

                if (candidate is not null)
                {
                    InstallVisual(entry, candidate);
                    candidate = null;
                }
            }
            finally
            {
                candidate?.Free();
            }
        }
        else
        {
            PoserAssetSource.RememberPick(path);
        }

        PoserPerformance? previous = _performance;
        next = CaptureCameraFocusReferences(next.WithSource(owner, track, path));

        if (previous != next)
            Record(new PerformanceEdit(previous, next));

        ApplyPerformance(next, new PickedTrack(slot, asset));
    }

    private PoserTrackAsset LoadTrack(TrackSlot slot, string path, bool reload)
    {
        if (slot != AudioSlot && !reload)
            foreach (PoserTrackAsset loaded in _tracks.Values)
            {
                if (loaded.Source == path && loaded.Motion is not null)
                    return ValidateTrack(slot, loaded);
            }

        return slot == AudioSlot ? PoserTrackAsset.LoadSound(path) : ValidateTrack(slot, PoserTrackAsset.LoadMotion(path));
    }

    private static PoserTrackAsset ValidateTrack(TrackSlot slot, PoserTrackAsset loaded)
    {
        if (slot == CameraSlot && loaded.Motion?.Camera is null)
            throw new InvalidDataException("The VMD contains no camera keys.");

        return loaded;
    }

    private static MmdBodyMotion BindBody(CharacterModel.MotionRig rig, MmdTrackLookup lookup)
    {
        var body = new MmdBodyMotion(rig.Body, lookup);

        if (body.BoundTrackCount == 0)
            throw new InvalidDataException("No supported body tracks in this VMD.");

        return body;
    }

    private static void BindFace(MmdFaceMotion face, PerformanceTrack track, MmdTrackLookup lookup)
    {
        bool bound = track switch
        {
            PerformanceTrack.Lips => face.BindLip(lookup),
            PerformanceTrack.Expression => face.BindExpression(lookup),
            PerformanceTrack.Gaze => face.BindGaze(lookup),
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

    private bool SyncTrack(TrackSlot slot, string source, PickedTrack? picked, Dictionary<string, PoserTrackAsset> motions)
    {
        if (picked is not null && picked.Slot == slot)
        {
            _tracks[slot] = picked.Asset;
            _trackErrors.Remove(slot);

            return true;
        }

        if (_tracks.TryGetValue(slot, out PoserTrackAsset? loaded) && loaded.Source == source)
            return false;

        bool removed = _tracks.Remove(slot);
        removed |= _trackErrors.Remove(slot);

        if (source.Length == 0)
            return removed;

        try
        {
            if (slot == AudioSlot)
            {
                _tracks[slot] = PoserTrackAsset.LoadSound(source);
            }
            else
            {
                if (!motions.TryGetValue(source, out PoserTrackAsset? motion))
                {
                    motion = PoserTrackAsset.LoadMotion(source);
                    motions.Add(source, motion);
                }

                _tracks[slot] = ValidateTrack(slot, motion);
            }
        }
        catch (Exception error) when (IsFileError(error))
        {
            _trackErrors[slot] = error.Message;
        }

        return true;
    }

    private void ApplyPerformance(PoserPerformance? next, PickedTrack? picked = null)
    {
        bool resample = next is not null && (_players.Count != 0 || _skyBaseline is not null || _watchCamera || _playing);
        ResetSequencePreview();
        PoserPerformance? previous = _performance;
        _performance = next;
        PrepareSequence();

        if (_cameraOnlyColliders && (next?.AvoidObstructions != true || next.CameraMotion.Length == 0))
            StopProps();

        _clearance.Frame = double.NaN;
        var motions = new Dictionary<string, PoserTrackAsset>(StringComparer.Ordinal);

        foreach (PoserTrackAsset asset in _tracks.Values)
        {
            if (asset.Motion is not null)
                motions.TryAdd(asset.Source, asset);
        }

        foreach (Guid id in _performers.Keys.ToArray())
        {
            if (next?.Performers.ContainsKey(id) == true)
                continue;

            if (_byId.ContainsKey(id))
                ReleasePerformer(_performers[id]);

            _performers.Remove(id);

            foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
            {
                var slot = new TrackSlot(id, layer);
                _tracks.Remove(slot);
                _trackErrors.Remove(slot);
            }
        }

        bool audioChanged = SyncTrack(AudioSlot, next?.Audio ?? "", picked, motions);
        SyncTrack(CameraSlot, next?.CameraMotion ?? "", picked, motions);

        if (audioChanged)
        {
            _soundtrack.Stream = _tracks.GetValueOrDefault(AudioSlot)?.Sound;
            _soundLength = _soundtrack.Stream?.GetLength() ?? 0;
        }

        if (next is not null)
            foreach ((Guid id, PoserPerformerTracks layers) in next.Performers)
            {
                if (!_performers.TryGetValue(id, out Performer? performer))
                {
                    performer = new Performer(_byId[id]);
                    _performers.Add(id, performer);
                }

                PoserPerformerTracks? oldLayers = previous?.Performers.GetValueOrDefault(id);
                var body = false;
                var face = false;

                foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
                {
                    var slot = new TrackSlot(id, layer);

                    if (picked?.Slot != slot && oldLayers?.Source(layer) == layers.Source(layer))
                        continue;

                    if (SyncTrack(slot, layers.Source(layer), picked, motions))
                    {
                        body |= layer == PerformanceTrack.Body;
                        face |= layer != PerformanceTrack.Body;
                    }
                }

                performer.Tracks = layers;
                performer.FocusOffset = next.CameraFocusOffset(layers);
                performer.FocusReferencePosition = layers.FocusReferencePosition;

                if (body || face)
                {
                    BindPerformer(performer, body, face);
                }
                else if ((oldLayers != layers || previous?.Sequence != next.Sequence) && performer.Actor is not null)
                {
                    UpdatePerformerEnd(performer);

                    if (!resample && performer.Eligible)
                        SeekPerformer(performer);
                }
            }

        UpdateDuration();
        SetDancePhysics();
        RefreshFocusMarkers();

        if (CameraTrack is null && !_hasCuts && _watchCamera)
            WatchPerformance(false);

        if (resample)
        {
            SeekPerformance(_frame);
        }
        else
        {
            RefreshPerformanceCamera();

            if (audioChanged || previous?.Sequence.Speed != next?.Sequence.Speed)
                SyncMusic();
        }

        RefreshTransport();
        RefreshInspector();
        RefreshHistory();
    }

    private void BindPerformer(Performer performer, bool body, bool face)
    {
        if (performer.Entry.Visual is not PoserCharacter actor)
            return;

        bool newRig = performer.Actor != actor || actor.MotionRig is null;

        if (actor.MotionRig is null)
        {
            Guid id = performer.Entry.Item.Id;
            var hasMotion = false;

            foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
                hasMotion |= _tracks.ContainsKey(new TrackSlot(id, layer));

            if (!hasMotion)
                return;

            actor = PoserCharacter.Create(actor.Document, performer.Entry.Item, _characterLighting!, true);
            InstallVisual(performer.Entry, actor);
        }

        performer.Actor = actor;
        CharacterModel.MotionRig rig = actor.MotionRig!;
        Guid owner = performer.Entry.Item.Id;

        if (newRig)
        {
            body = face = true;
            performer.SightlineBones = BindCameraSightlines(rig.Body);
        }

        if (body)
        {
            performer.Body = null;
            performer.TrackUsage.Remove(PerformanceTrack.Body);
            var slot = new TrackSlot(owner, PerformanceTrack.Body);

            if (_tracks.GetValueOrDefault(slot)?.Motion is { } motion)
            {
                var lookup = new MmdTrackLookup(motion);

                try
                {
                    performer.Body = BindBody(rig, lookup);
                    _trackErrors.Remove(slot);
                }
                catch (InvalidDataException error)
                {
                    _trackErrors[slot] = error.Message;
                }

                performer.TrackUsage[PerformanceTrack.Body] = new MmdBindingUsage(lookup.Resolved, lookup.Conflicts);
            }
        }

        if (face)
        {
            if (!newRig)
                performer.Face?.Release();

            performer.Face = new MmdFaceMotion(rig.Face, rig.FaceAnimation, performer.Entry.Item.Pose.Face, rig);
            performer.FaceBound = false;

            foreach (PerformanceTrack track in FacialTracks)
            {
                performer.TrackUsage.Remove(track);
                var slot = new TrackSlot(owner, track);

                if (_tracks.GetValueOrDefault(slot)?.Motion is not { } motion)
                    continue;

                var lookup = new MmdTrackLookup(motion);

                try
                {
                    BindFace(performer.Face, track, lookup);
                    performer.FaceBound = true;
                    _trackErrors.Remove(slot);
                }
                catch (InvalidDataException error)
                {
                    _trackErrors[slot] = error.Message;
                }

                performer.TrackUsage[track] = new MmdBindingUsage(lookup.Resolved, lookup.Conflicts);
            }
        }

        UpdateMmdCoverage(performer);
        performer.HasBinding = performer.Body is not null || performer.FaceBound;
        UpdatePerformerEnd(performer);
        performer.Visible = performer.Entry.Pivot.IsVisibleInTree();

        if (performer.Visible)
        {
            if (body || newRig)
                SeekPerformer(performer);
            else
                SamplePerformer(performer, false);
        }

        performer.Playback.Step(PerformanceAction.Bind, _frame);
    }

    private void UpdatePerformerEnd(Performer performer)
    {
        PoserPerformerTracks tracks = performer.Tracks;
        double sequenceEnd = 0;

        foreach (SequenceRole role in Sequence.Roles.Values)
        {
            if (role.Target != performer.Entry.Item.Id)
                continue;

            sequenceEnd = Sequence.End();

            break;
        }

        performer.Playback.SetDuration([new NativeSequence.TrackEnd(tracks.BodyTiming?.End ?? -1, performer.Body?.LastFrame ?? 0), new NativeSequence.TrackEnd(tracks.LipsTiming?.End ?? -1, performer.Face?.LipLastFrame ?? 0), new NativeSequence.TrackEnd(tracks.ExpressionTiming?.End ?? -1, performer.Face?.ExpressionLastFrame ?? 0), new NativeSequence.TrackEnd(tracks.GazeTiming?.End ?? -1, performer.Face?.GazeLastFrame ?? 0), new NativeSequence.TrackEnd(sequenceEnd, 0)]);
    }

    private unsafe void UpdateDuration()
    {
        const int stackLimit = 256;
        Span<double> ends = _performers.Count <= stackLimit ? stackalloc double[_performers.Count] : new double[_performers.Count];
        var count = 0;

        foreach (Performer performer in _performers.Values)
        {
            if (performer.Eligible)
                ends[count++] = performer.Playback.End;
        }

        var camera = new NativeSequence.TrackEnd(_performance?.CameraTiming?.End ?? -1, CameraTrack?.LastFrame ?? 0);
        var length = new NativeSequence.PlaybackLength(camera, Sequence.End(), _performance?.AudioTiming?.End ?? _soundLength, _playing ? 1 : 0);
        NativeSequence.Event playback;

        fixed (double* performers = ends)
        {
            playback = NativeSequence.Runtime->UpdateDuration(ref _clock, length, performers, count);
        }

        if (playback == NativeSequence.Event.Finish)
            FinishPerformance();
    }

    private void RefreshPerformanceBranch(SceneEntry branch, PoserItem previous, bool newVisual)
    {
        var changed = false;

        foreach (Performer performer in _performers.Values)
        {
            Node3D pivot = performer.Entry.Pivot;

            if (pivot != branch.Pivot && !branch.Pivot.IsAncestorOf(pivot))
                continue;

            bool visible = pivot.IsVisibleInTree();

            if (newVisual && performer.Entry == branch)
            {
                performer.Actor = null;
                performer.Body = null;
                performer.Face = null;
                performer.TrackUsage.Clear();
                performer.Coverage = [];
                performer.FaceBound = false;
                performer.HasBinding = false;
                performer.Playback.Step(PerformanceAction.Running, _frame);
                performer.Visible = visible;

                if (visible)
                    BindPerformer(performer, true, true);
            }
            else if (performer.Visible != visible)
            {
                performer.Visible = visible;

                if (visible)
                {
                    if (performer.Actor is null)
                        BindPerformer(performer, true, true);
                    else
                        SeekPerformer(performer);
                }
                else
                {
                    SetPerformerPhysics(performer, false);
                }
            }
            else if (performer.Eligible && performer.Actor is not null && !performer.Playback.Holding)
            {
                if (previous.ParentId != branch.Item.ParentId)
                    SeekPerformer(performer);
                else
                    SamplePerformer(performer, false);
            }

            changed = true;
        }

        if (!changed)
        {
            if (_sceneCharacters.Count == 1 && (branch == _sceneCharacters[0] || branch.Pivot.IsAncestorOf(_sceneCharacters[0].Pivot)))
                RefreshCharacterRelativeCamera();

            return;
        }

        UpdateDuration();
        RefreshPausedFacePreview();
        SetDancePhysics();
        _clearance.Frame = double.NaN;
        RefreshPerformanceCamera();
        RefreshTransport();
    }

    private bool ActivatePerformance()
    {
        if (_performance is null)
            return false;

        Node3D? selectedVisual = _selected?.Visual;

        foreach (Performer performer in _performers.Values)
        {
            if (performer.Actor is null && performer.Entry.Pivot.IsVisibleInTree())
                BindPerformer(performer, true, true);
        }

        UpdateDuration();

        if (selectedVisual != _selected?.Visual)
        {
            RefreshInspector();
            PresentGizmo();
        }

        return _lastFrame != 0 || CameraTrack is not null || _performers.Values.Any(static performer => performer.Eligible);
    }

    private void ReleasePerformer(Performer performer)
    {
        if (performer.Actor is not { } actor)
            return;

        SetPerformerPhysics(performer, false);
        performer.Actor = null;
        performer.Body = null;
        performer.Face = null;

        if (performer.Entry.Visual == actor)
        {
            PoserCharacter still = BuildCharacter(performer.Entry.Item, actor.Document);
            InstallVisual(performer.Entry, still);
            performer.SightlineBones = BindCameraSightlines(still.Rig);
        }
    }

    private void StopPerformance(bool restore = true)
    {
        ResetSequencePreview();
        StopProps();
        _playing = false;
        _scrubbing = false;
        SetFrame(0);
        _clearance.Frame = double.NaN;
        _soundtrack.Stop();
        SetPhysicsProcess(false);
        WatchPerformance(false);

        foreach (Performer performer in _performers.Values)
        {
            if (restore)
            {
                ReleasePerformer(performer);
            }
            else
            {
                SetPerformerPhysics(performer, false);
                performer.Actor = null;
            }
        }

        PresentCameraFocusPoints();
        RefreshTransport();
        RefreshInspector();
    }

    private unsafe void TogglePerformance()
    {
        if (!ActivatePerformance() || _lastFrame <= 0)
            return;

        if (!_playing)
            SeekPerformance(NativeSequence.Runtime->Resume(_clock, LoopStart, LoopEnd));

        _playing = !_playing;
        SetPhysicsProcess(_playing);
        RefreshPausedFacePreview();
        SetDancePhysics();
        SyncMusic();
        RefreshTransport();
    }

    private void FinishPerformance(bool finishCurrentTick = false)
    {
        _playing = false;
        SetPhysicsProcess(false);
        _soundtrack.Stop();
        RefreshPausedFacePreview();
        SetDancePhysics(finishCurrentTick);
        RefreshTransport();
    }

    private void SetDancePhysics(bool finishCurrentTick = false)
    {
        bool advance = AnimationRunning;

        if (advance)
            PreparePropColliders();

        foreach (Performer performer in _performers.Values)
        {
            if (performer.Actor is null || (finishCurrentTick && performer.Playback.PendingHold))
                continue;

            bool running = performer.Playback.Step(PerformanceAction.Physics, _frame, advance && performer.Eligible);
            SetPerformerPhysics(performer, running);

            if (running && performer.Playback.NeedsReset)
                SeekPerformer(performer);
        }
    }

    private void SetPerformerPhysics(Performer performer, bool running)
    {
        if (performer.Actor?.MotionRig is not { } rig)
            return;

        performer.Playback.Step(PerformanceAction.Running, _frame, running);
        // CharacterSkeleton still publishes paused and scrubbed poses in _Process.

        rig.Physics.Secondary.SetRunning(running);
        rig.Physics.Hair.SetRunning(running);

        if (rig.Physics.Cloth is { } cloth)
        {
            cloth.Authored = false;
            cloth.SetRunning(running);
        }
    }

    private void HoldAfterPhysics(Performer performer)
    {
        // Let secondary motion read the final body sample in its usual physics callbacks.
        Callable.From(CompleteHold).CallDeferred();

        void CompleteHold()
        {
            if (IsInsideTree() && performer.Playback.PendingHold)
                SetPerformerPhysics(performer, false);
        }
    }

    private void SeekPerformance(double frame)
    {
        if (!ActivatePerformance())
            return;

        SetFrame(frame);
        _clearance.Frame = double.NaN;

        if (AnimationRunning)
            PreparePropColliders();

        SampleProps();

        foreach (Performer performer in _performers.Values)
        {
            if (performer.Eligible && performer.Actor is not null)
                SeekPerformer(performer);
        }

        SetDancePhysics();
        SampleSequence(true);
        SyncMusic();
        DisplayFrame();
    }

    private void SeekPerformer(Performer performer)
    {
        CharacterModel.MotionRig rig = performer.Actor!.MotionRig!;
        bool rebuildPhysics = performer.Playback.Step(PerformanceAction.Seek, _frame, AnimationRunning);

        if (_scrubbing)
            SamplePerformer(performer, false);
        else if (rebuildPhysics)
            rig.Physics.RebuildForPose(ResetPose);
        else
            ResetPose();

        rig.Physics.Cloth?.Refit();

        void ResetPose()
        {
            if (performer.Body is null)
                performer.Actor.ApplyStillBody(performer.Entry.Item.Pose);
            else
                rig.Body.ResetBonePoses();

            SamplePerformer(performer, true);
            rig.ResetSprings();
        }
    }

    private unsafe float SourceFrame(AssignmentTiming? timing)
    {
        if (timing is null)
            return (float)_frame;

        return NativeSequence.Runtime->SourceFrame(timing.Timing, Seconds);
    }

    private MmdFaceMotion.Frames FaceFrames(PoserPerformerTracks tracks) => new(SourceFrame(tracks.LipsTiming), SourceFrame(tracks.ExpressionTiming), SourceFrame(tracks.GazeTiming));

    private void SamplePerformer(Performer performer, bool reset)
    {
        bool sampledBody = reset;

        if (performer.Body is { } body)
        {
            float frame = SourceFrame(performer.Tracks.BodyTiming);

            sampledBody = performer.Playback.Step(PerformanceAction.Body, frame, reset);

            if (sampledBody && performer.Playback.BeforeBody)
                performer.Actor!.ApplyStillBody(performer.Entry.Item.Pose);
            else if (sampledBody)
                body.Apply(frame, _propsActive && !_cameraOnlyColliders ? _pelvisSupport : null);

            performer.Actor!.MotionRig!.MoveHead(reset);
        }

        performer.Face?.Apply(FaceFrames(performer.Tracks), reset, performer == _pausedFacePreview);

        if (sampledBody && performer.Entry.Player is { } player && player.Bound == performer.Actor && player.Base.Length != 0)
            performer.Actor!.Rig.CopyPoses(player.Base);

        if (_previewImage is not null && (!_playing || reset))
            _previewPending = true;
    }

    private void RefreshPausedFacePreview()
    {
        Performer? preview = null;

        if (!_playing && _editorUi.Visible && _inspectorPanel == InspectorPanel.Selection && _characterTab == CharacterTab.Face && _selected is { } entry && _performers.TryGetValue(entry.Item.Id, out Performer? selected) && selected is { Eligible: true, Actor: not null })
            preview = selected;

        if (_pausedFacePreview == preview)
            return;

        if (_pausedFacePreview is { Eligible: true, Actor: not null } previous)
            previous.Face?.Apply(FaceFrames(previous.Tracks));

        _pausedFacePreview = preview;

        if (preview is not null)
            preview.Face?.Apply(FaceFrames(preview.Tracks), previewDefault: true);
    }

    private void RefreshPerformanceCamera()
    {
        if (_watchCamera && CameraTrack is not null)
            EvaluateMotionCamera();

        PresentCameraFocusPoints();
    }

    private void WatchPerformance(bool authored)
    {
        _watchCamera = authored && (CameraTrack is not null || _hasCuts) && ActivatePerformance();

        if (_watchCamera)
        {
            EndInteraction();
            _clearance.Frame = double.NaN;
            SampleProps();
            SampleSequence();
            _performanceCamera.MakeCurrent();
        }
        else
        {
            _editor.MakeCurrent();
        }

        _cameraView.SetPressedNoSignal(_watchCamera);
        PresentCameraFocusPoints();
        PresentGizmo();
    }

    private sealed record PerformanceEdit(PoserPerformance? Previous, PoserPerformance? Next) : SceneEdit(-1, null, null);
    private readonly record struct TrackSlot(Guid Actor, PerformanceTrack Kind);
    private sealed record PickedTrack(TrackSlot Slot, PoserTrackAsset Asset);

    private sealed class Performer(SceneEntry entry)
    {
        internal readonly SceneEntry Entry = entry;
        internal readonly Dictionary<PerformanceTrack, MmdBindingUsage> TrackUsage = [];
        internal PoserCharacter? Actor;
        internal MmdBodyMotion? Body;
        internal string[] Coverage = [];
        internal MmdFaceMotion? Face;
        internal bool FaceBound, HasBinding, Visible;
        internal Vector3? FocusOffset;
        internal Vector3? FocusReferencePosition;
        internal NativeSequence.PerformanceState Playback;
        internal int[] SightlineBones = [];
        internal PoserPerformerTracks Tracks = null!;
        internal bool Eligible => Visible && HasBinding;
    }
}