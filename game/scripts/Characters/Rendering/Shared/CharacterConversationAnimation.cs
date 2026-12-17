using Track = AAReborn.Formats.Original.CharacterPose.Track;
using Godot;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.AI;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterConversationAnimation : Node
{
    private const int MinimumBreathingPeriodMilliseconds = 3000;
    private const int BreathingPeriodRange = 2001;
    private const int MillisecondsPerSecond = 1000;
    private const int PhysicsPriority = -20;
    private const int FirstSuppressedBreathingClip = 1;
    private const int LastSuppressedBreathingClip = 42;
    private const int ExtraSuppressedBreathingClip = 44;
    private const float BreathingAmplitude = 0.03f;
    private const float BreathingNearDistance = 5;
    private const float BreathingDistanceRange = 15;
    private const string BreathingSpineBone = "a01_J_Spin_020";
    private const float DegreesPerRevolution = 360f;
    private const float RadiansPerDegree = 0.01745329238474369f;

    // The stock item XA makes the unopened package opaque during these two poses.
    private enum CondomPackageClip
    {
        Show = 31,
        ShowAlternate = 32
    }

    private enum SkirtAnimationClip
    {
        HoldAgainstGust = 36,
        Lift = 37,
        Fidget = 38
    }

    private sealed record CondomPackage(Node3D Model, string MotionFrame, CharacterAppearanceMotion.BoneAnimation Motion);

    private static readonly StringName AnimationClipKey = "animation_clip";
    private static readonly StringName AnimationFrameKey = "animation_frame";
    private Timeline _timeline = null!;
    private Timeline? _skirtTimeline;
    private Node3D _model = null!;
    private Skeleton3D _rig = null!;
    private Node3D[] _attachments = [];
    private NativeAnimation.Bone[] _bones = [];
    private NativeAnimation.Bone[] _skirtBones = [];
    private SkirtTrack[] _skirtTracks = [];
    private ulong _rigVersion = ulong.MaxValue;
    private int _neck;
    private int _spine;
    private readonly record struct SkirtTrack(int Bone, int Track);
    private Transform3D _initialNeckInverse;
    private Transform3D _headAdjustment = Transform3D.Identity;
    private bool _editorAnimation;
    private CharacterModel.ConversationPose _pose = null!;
    private CharacterPhysics _physics = null!;
    private CharacterConversationFace? _face;
    private int _appliedClip;
    private CondomPackage? _condomPackage;
    private Dictionary<string, Transform3D>? _packageLocals;
    private readonly record struct PhotoBoneOverride(int Index, Transform3D BasePose, Transform3D AppliedPose);
    private readonly List<PhotoBoneOverride> _photoOverrides = [];
    private int _breathingPeriodMilliseconds;
    private double _breathingClockMilliseconds;

    internal sealed record PoseRig(CharacterRig Body, Node3D[] Attachments, Transform3D InitialNeck, CharacterPhysics Physics);
    internal sealed record Playback(byte[] Motion, int Clip, CharacterModel.ConversationPose Pose, bool Editor = false)
    {
        internal CharacterConversationAnimation? Previous { get; init; }
    }

    internal int CurrentClip => _timeline.CurrentClip;

    internal static CharacterConversationAnimation Create(Node3D model, PoseRig rig, Playback playback, CharacterConversationFace? face)
    {
        var animation = new CharacterConversationAnimation
        {
            Name = "ConversationAnimation",
            // Authored motion drives fixed BPS anchors before BPS (0) and TTY (10).
            ProcessPhysicsPriority = PhysicsPriority,
            _timeline = playback.Previous?._timeline ?? new Timeline(playback.Motion, playback.Clip),
            _model = model,
            _rig = rig.Body.Skeleton,
            _attachments = rig.Attachments,
            _initialNeckInverse = rig.InitialNeck.AffineInverse(),
            _pose = playback.Pose,
            _physics = rig.Physics,
            _face = face,
            _appliedClip = playback.Clip,
            _editorAnimation = playback.Editor,
        };
        if (playback.Previous is { } previous)
        {
            animation.KeepBreathingPhase(previous);
        }
        else if (!playback.Editor)
        {
            // Conversation setup 0x4498D4 draws the period and initial clock independently.
            animation._breathingPeriodMilliseconds = MinimumBreathingPeriodMilliseconds + CampusRandom.Draw() % BreathingPeriodRange;
            animation._breathingClockMilliseconds = MinimumBreathingPeriodMilliseconds + CampusRandom.Draw() % BreathingPeriodRange;
        }
        if (!playback.Editor)
            rig.Physics.ConversationSkirtFrontWriteback = WritesFrontSkirt(animation.CurrentClip);

        model.AddChild(animation);

        return animation;
    }

    internal void BindSkirtAnimation(byte[] xa, CharacterConversationAnimation? previous)
    {
        _skirtTimeline = previous?._skirtTimeline ?? new Timeline(xa, _timeline.CurrentClip, previous?._timeline);
        BindSkirtTracks();
        ApplySkirtFrames(resetPoses: true);
    }

    internal void SelectClip(int clip, bool restorePhotoPose = false, float? frame = null)
    {
        _skirtTimeline?.SelectClip(clip, immediate: PhotoJoints is not null);
        bool changed = _timeline.SelectClip(clip, immediate: _editorAnimation);
        if (changed)
            _model.SetMeta("preview_clip", clip);

        if (frame is { } position)
        {
            _timeline.Seek(position);
            _skirtTimeline?.Seek(position);
        }
        if (restorePhotoPose || changed && _editorAnimation)
            AdvancePose(0, resetPoses: false, rebuildPhysics: restorePhotoPose);
    }

    private void KeepBreathingPhase(CharacterConversationAnimation previous)
    {
        _breathingPeriodMilliseconds = previous._breathingPeriodMilliseconds;
        _breathingClockMilliseconds = previous._breathingClockMilliseconds;
    }

    internal void RefreshPose(bool resetPoses = false)
    {
        AdvancePose(0, resetPoses);
    }

    internal void RefreshAttachments(Node3D[] attachments, Transform3D headAdjustment)
    {
        _attachments = attachments;
        _headAdjustment = headAdjustment;
        _PhysicsProcess(0);
    }

    internal void BindCondomPackage(Node3D package, string motionFrame, CharacterAppearanceMotion.BoneAnimation motion)
    {
        _condomPackage = new(package, motionFrame, motion);
        UpdateCondomPackage();
    }

    public override void _PhysicsProcess(double delta)
    {
        AdvancePose(delta, resetPoses: false);
    }

    internal IReadOnlyDictionary<string, Transform3D>? PhotoJoints { get; set; }
    internal Vector2 PhotoFrameRange(int clip)
    {
        return _timeline.FrameRange(clip);
    }

    internal float PhotoFrame => _timeline.Frame;

    private void AdvancePose(double delta, bool resetPoses, bool rebuildPhysics = false)
    {
        ulong version = _rig.GetVersion();
        if (_photoOverrides.Count > 0)
        {
            // Restore bones outside the animation before resampling, unless physics or a rig rebuild replaced their pose.
            if (_rigVersion == version)
            {
                foreach (var joint in _photoOverrides)
                    if (_rig.GetBonePose(joint.Index).IsEqualApprox(joint.AppliedPose))
                        _rig.SetBonePose(joint.Index, joint.BasePose);
            }
            _photoOverrides.Clear();
        }
        if (PhotoJoints is null)
        {
            _timeline.Advance(delta);
            _skirtTimeline?.Advance(delta);
        }
        _pose.Sample(version, _timeline);
        if (_rigVersion != version)
            BindBones(version);

        if (PhotoJoints is not null)
        {
            foreach (var (bone, adjustment) in PhotoJoints)
            {
                int index = _rig.FindBone(bone);
                if (index >= 0 && _rig.GetBoneParent(index) < 0)
                    continue;
                if (_pose.Local(bone) is not { } local)
                {
                    if (index < 0)
                        continue;
                    local = _rig.GetBoneRest(index);
                }
                _pose.Override(bone, local * adjustment);
            }
        }
        // DEVIATION: AA2Edit breathes in most poses. Creator holds the pose steady for editing.
        if (!_editorAnimation)
            ApplyBreathing(delta);
        _face?.ConstrainNeck(_pose, delta);
        _pose.Map();

        if (rebuildPhysics || _appliedClip != _timeline.CurrentClip)
        {
            if (!_editorAnimation)
                _physics.ConversationSkirtFrontWriteback = WritesFrontSkirt(_timeline.CurrentClip);

            // DEVIATION: 0x472290 resets skirt bodies by tag when restoring write-back; Reborn uses its full BPS rebuild after the crossfade. Reason: rebind joints and reset velocities in the completed pose.
            _physics.RebuildForPose(ResetPose);
        }
        else
        {
            if (resetPoses)
                _rig.ResetBonePoses();

            ApplyFrames(resetPoses);
        }

        UpdateCondomPackage();

        _appliedClip = _timeline.CurrentClip;
        _model.SetMeta(AnimationClipKey, _timeline.CurrentClip);
        _model.SetMeta(AnimationFrameKey, _timeline.Frame);
    }

    private void ResetPose()
    {
        _rig.ResetBonePoses();
        ApplyFrames(resetPoses: true);
    }

    private void UpdateCondomPackage()
    {
        if (_condomPackage is not { } package)
            return;

        if ((CondomPackageClip)_timeline.CurrentClip is CondomPackageClip.Show or CondomPackageClip.ShowAlternate)
        {
            _packageLocals ??= new(StringComparer.Ordinal);
            _packageLocals.Clear();
            package.Motion.Sample(_timeline.Frame, _packageLocals);
            var sampled = _packageLocals.TryGetValue(package.MotionFrame, out var motion) ? motion : _pose.Local(package.MotionFrame);
            if (sampled is { } pose)
            {
                package.Model.Transform = pose;
                package.Model.Show();
                return;
            }
        }

        package.Model.Hide();
    }

    private void ApplyFrames(bool resetPoses)
    {
        NativeAnimation.Submit(_rig, _bones, _pose.Frames);
        _physics.RememberSkirtPoses(_rig, _bones);

        ApplySkirtFrames(resetPoses);
        if (PhotoJoints is { Count: > 0 })
        {
            foreach (var (name, offset) in PhotoJoints)
            {
                int bone = _rig.FindBone(name);
                if (bone < 0 || offset == Transform3D.Identity || _rig.GetBoneParent(bone) >= 0 && _pose.Index(name) >= 0)
                    continue;

                var basePose = _rig.GetBonePose(bone);
                _rig.SetBonePose(bone, basePose * offset);
                _photoOverrides.Add(new(bone, basePose, _rig.GetBonePose(bone)));
            }
        }
        if (_neck >= 0)
        {
            var neck = _pose.Frames[_neck].Global;
            if (_photoOverrides.Count > 0 && _rig.FindBone("a01_J_Neck_03") is >= 0 and var neckIndex)
                neck = _rig.GetBoneGlobalPose(neckIndex);
            Transform3D headDelta = neck * _initialNeckInverse * _headAdjustment;
            CharacterModel.MoveHead(_attachments, headDelta, resetPoses);
            if (resetPoses && PhotoJoints is not null)
                _face?.ApplyEditorGaze();
        }
    }

    private void BindBones(ulong version)
    {
        _bones = new NativeAnimation.Bone[_rig.GetBoneCount()];
        int count = 0;
        for (int bone = 0; bone < _bones.Length; bone++)
        {
            int frame = _pose.Index(_rig.GetBoneName(bone));
            if (frame < 0)
                continue;

            int parent = _rig.GetBoneParent(bone);
            _bones[count++] = new NativeAnimation.Bone
            {
                Index = bone,
                Frame = frame,
                ParentBone = parent,
                ParentFrame = parent < 0 ? -1 : _pose.Index(_rig.GetBoneName(parent))
            };
        }

        Array.Resize(ref _bones, count);
        _neck = _pose.Index("a01_J_Neck_03");
        _spine = _rig.FindBone(BreathingSpineBone);
        _rigVersion = version;
        BindSkirtTracks();
    }

    private void BindSkirtTracks()
    {
        if (_skirtTimeline is not { } timeline)
            return;

        var tracks = timeline.Tracks;
        Dictionary<string, int> indices = new(tracks.Length, StringComparer.Ordinal);
        for (int index = 0; index < tracks.Length; index++)
            indices[tracks[index].Name] = index;

        List<SkirtTrack> bindings = new(indices.Count);
        foreach (var (name, index) in indices)
        {
            int bone = _rig.FindBone(name);
            if (bone >= 0)
                bindings.Add(new(bone, index));
        }

        _skirtTracks = bindings.ToArray();
        _skirtBones = new NativeAnimation.Bone[_skirtTracks.Length];
    }

    private void ApplySkirtFrames(bool resetPoses)
    {
        if (_skirtTimeline is not { } timeline)
            return;

        var poses = timeline.Sample();
        int count = 0;
        foreach (var track in _skirtTracks)
        {
            ref readonly var pose = ref poses[track.Track];
            if (_physics.PrepareAnimationBone(_rig, track.Bone, pose, resetPoses))
                _skirtBones[count++] = new NativeAnimation.Bone { Index = track.Bone, Frame = -1, Pose = pose };
        }

        if (count > 0)
            NativeAnimation.Submit(_rig, _skirtBones.AsSpan(0, count));
    }

    private static bool WritesFrontSkirt(int clip)
    {
        return (SkirtAnimationClip)clip is not (SkirtAnimationClip.HoldAgainstGust or SkirtAnimationClip.Lift or SkirtAnimationClip.Fidget);
    }

    private void ApplyBreathing(double delta)
    {
        int clip = _timeline.CurrentClip;
        if (SuppressesBreathing(clip) || _pose.Frame("Null_kao") is not { } reference)
            return;

        if (_spine < 0 || !_model.IsInsideTree() || _model.GetViewport().GetCamera3D() is not { } camera)
            return;

        if (double.IsFinite(delta) && delta > 0)
        {
            _breathingClockMilliseconds = (_breathingClockMilliseconds + delta * MillisecondsPerSecond) % _breathingPeriodMilliseconds;
        }

        var worldReference = _model.ToGlobal(reference.Origin);
        float distance = camera.GlobalPosition.DistanceTo(worldReference);
        float breathingYOffset = BreathingOffset(
            clip,
            _breathingClockMilliseconds,
            _breathingPeriodMilliseconds,
            distance);
        var spine = _pose.Local(BreathingSpineBone) ?? _rig.GetBoneRest(_spine);
        // Native row-vector G=A*(L*P) becomes parent*local*extra in Godot.
        // Apply the extra local Y translation through the authored local basis.
        spine.Origin += spine.Basis * new Vector3(0, breathingYOffset, 0);
        _pose.SetLocal(BreathingSpineBone, spine);
    }

    internal static float BreathingOffset(
        int clip,
        double clockMilliseconds,
        int periodMilliseconds,
        float distance)
    {
        if (SuppressesBreathing(clip) || periodMilliseconds <= 0)
        {
            return 0;
        }
        // Literal binary32 constants at 0x73650C, 0x736848, 0x736410 and 0x7364A8.
        float distanceWeight = (distance - BreathingNearDistance) * (1f / BreathingDistanceRange);
        float amplitude = BreathingAmplitude * Mathf.Clamp(distanceWeight, 0, 1);
        float phase = (float)(clockMilliseconds / periodMilliseconds) * DegreesPerRevolution * RadiansPerDegree;

        return amplitude * Mathf.Cos(phase);
    }

    private static bool SuppressesBreathing(int clip)
    {
        return clip is >= FirstSuppressedBreathingClip and <= LastSuppressedBreathingClip or ExtraSuppressedBreathingClip;
    }

    // XA uses a duration in seconds, not a fixed frames-per-second assumption.
    // Layout and equations: research/characters/animation-semantics.md, 0x6010F0/0x6012C0.
    internal sealed class Timeline
    {
        private enum Easing : byte
        {
            Linear = 0,
            QuadraticIn = 1,
            QuadraticOut = 2,
            Cosine = 3
        }


        private readonly record struct Clip(
            float Duration,
            float StartFrame,
            float EndFrame,
            bool Loop,
            byte LoopLimit,
            bool TransitionAtEnd,
            int NextClip,
            bool Reverse,
            uint FadeMilliseconds,
            Easing Easing)
        {
            internal float InitialFrame
            {
                get
                {
                    return Reverse ? EndFrame : StartFrame;
                }
            }
        }

        private sealed class ClipPlaybackState(int clip, float frame)
        {
            internal readonly int Clip = clip;
            internal float Frame = frame;
            internal byte Loops;
        }

        private readonly byte[] _animationBytes;
        private readonly Clip[] _clips = new Clip[CharacterPose.ClipCount];
        private readonly NativeAnimation.Track[] _bindings;
        private readonly Transform3D[] _samples;
        private NativeAnimation.Playback? _lastSample;
        internal Track[] Tracks { get; }
        private ClipPlaybackState _currentPlayback;
        private ClipPlaybackState? _queued;
        private double _fadeElapsed;

        internal int CurrentClip
        {
            get
            {
                return _currentPlayback.Clip;
            }
        }

        internal float Frame
        {
            get
            {
                return _currentPlayback.Frame;
            }
        }

        internal float Progress
        {
            get
            {
                var clip = _clips[_currentPlayback.Clip];
                float span = clip.EndFrame - clip.StartFrame;
                if (span <= 0)
                    return 0;

                float travel = clip.Reverse ? clip.EndFrame - Frame : Frame - clip.StartFrame;

                return Math.Clamp(travel / span, 0, 1);
            }
        }

        internal Timeline(byte[] animationBytes, int initialClip, Timeline? phaseSource = null)
        {
            if (!CharacterPose.IsAnimationOnly(animationBytes) || !CharacterPose.IsClipIndex(initialClip))
            {
                throw new InvalidDataException("Invalid conversation XA animation.");
            }

            _animationBytes = animationBytes;
            for (int clipSlot = 0; clipSlot < _clips.Length; clipSlot++)
            {
                var native = CharacterPose.ReadClip(animationBytes, clipSlot);
                var (duration, startFrame, endFrame) = native;
                if (!float.IsFinite(duration) || !float.IsFinite(startFrame) || !float.IsFinite(endFrame) || duration < 0 || startFrame < 0 || endFrame < startFrame)
                {
                    throw new InvalidDataException("Invalid conversation XA clip range or duration.");
                }

                _clips[clipSlot] = new(duration, startFrame, endFrame, native.LoopFlag == 1, native.LoopLimit,
                    native.HasSuccessor, native.Successor, native.Reverse, native.FadeMilliseconds, (Easing)native.Easing);
            }

            Tracks = CharacterPose.ReadTracks(animationBytes, 0, "Invalid conversation XA track count.").ToArray();
            _bindings = new NativeAnimation.Track[Tracks.Length];
            _samples = new Transform3D[Tracks.Length];
            for (int index = 0; index < Tracks.Length; index++)
                _bindings[index] = new(Tracks[index], animationBytes);

            var clip = _clips[initialClip];
            float frame = phaseSource is null ? clip.InitialFrame : Mathf.Lerp(clip.InitialFrame, clip.Reverse ? clip.StartFrame : clip.EndFrame, phaseSource.Progress);
            _currentPlayback = new ClipPlaybackState(initialClip, frame);
        }

        internal Vector2 FrameRange(int clip)
        {
            return new(_clips[clip].StartFrame, _clips[clip].EndFrame);
        }

        internal void Seek(float frame)
        {
            var clip = _clips[_currentPlayback.Clip];
            _currentPlayback.Frame = Math.Clamp(frame, clip.StartFrame, clip.EndFrame);
        }

        internal bool SelectClip(int clip, bool immediate = false)
        {
            if (!CharacterPose.IsClipIndex(clip) || _queued?.Clip == clip || _queued is null && _currentPlayback.Clip == clip)
            {
                return false;
            }

            var requestedPlayback = new ClipPlaybackState(clip, _clips[clip].InitialFrame);
            if (immediate || _clips[_currentPlayback.Clip].FadeMilliseconds == 0)
            {
                _currentPlayback = requestedPlayback;
                _queued = null;
            }
            else
            {
                _queued = requestedPlayback;
                _fadeElapsed = 0;
            }

            return true;
        }

        internal void Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds <= 0)
            {
                return;
            }

            if (_queued is { } incoming)
            {
                AdvanceState(_currentPlayback, seconds, fading: true);
                AdvanceState(incoming, seconds, fading: true);
                _fadeElapsed += seconds * MillisecondsPerSecond;
                if (_fadeElapsed >= _clips[_currentPlayback.Clip].FadeMilliseconds)
                {
                    _currentPlayback = incoming;
                    _queued = null;
                }
            }
            else if (AdvanceState(_currentPlayback, seconds, fading: false))
            {
                SelectClip(_clips[_currentPlayback.Clip].NextClip);
            }
        }

        private bool AdvanceState(ClipPlaybackState playbackState, double seconds, bool fading)
        {
            var clip = _clips[playbackState.Clip];
            float width = clip.EndFrame - clip.StartFrame;
            if (clip.Duration == 0 || width == 0)
            {
                return false;
            }

            float delta = (float)(width * seconds / clip.Duration);
            playbackState.Frame += clip.Reverse ? -delta : delta;
            bool ended = clip.Reverse ? playbackState.Frame < clip.StartFrame : playbackState.Frame > clip.EndFrame;
            if (!ended)
            {
                return false;
            }

            if (!fading)
            {
                bool repeat = clip.Loop;
                if (clip.TransitionAtEnd)
                {
                    repeat = repeat && ++playbackState.Loops < clip.LoopLimit;
                }

                if (repeat)
                {
                    // Preserve exact endpoint equality, as the native clock only wraps past it.
                    float repeats = clip.Reverse ? (clip.StartFrame - playbackState.Frame) / width : (playbackState.Frame - clip.EndFrame) / width;
                    float roundedRepeats = MathF.Ceiling(repeats);
                    playbackState.Frame += clip.Reverse ? roundedRepeats * width : -roundedRepeats * width;

                    return false;
                }
                if (clip.TransitionAtEnd && CharacterPose.IsClipIndex(clip.NextClip))
                {
                    return true;
                }
            }
            playbackState.Frame = clip.Reverse ? clip.StartFrame : clip.EndFrame;

            return false;
        }

        internal ReadOnlySpan<Transform3D> Sample()
        {
            float crossfadeWeight = 0;
            if (_queued is not null)
            {
                float fadeFraction = (float)(_fadeElapsed / _clips[_currentPlayback.Clip].FadeMilliseconds);
                crossfadeWeight = Mathf.Clamp(fadeFraction, 0, 1);
                crossfadeWeight = _clips[_currentPlayback.Clip].Easing switch
                {
                    Easing.Linear => crossfadeWeight,
                    Easing.QuadraticIn => crossfadeWeight * crossfadeWeight,
                    Easing.QuadraticOut => (2 - crossfadeWeight) * crossfadeWeight,
                    Easing.Cosine => CosineWeight(crossfadeWeight),
                    _ => crossfadeWeight,
                };
            }

            var playback = new NativeAnimation.Playback(Frame, _queued?.Frame ?? -1, crossfadeWeight);
            if (_lastSample != playback)
            {
                NativeAnimation.Sample(_animationBytes, _bindings, _samples, playback);
                _lastSample = playback;
            }

            return _samples;
        }

        private static float CosineWeight(float weight)
        {
            float phase = Mathf.Pi * weight;

            return (1 - Mathf.Cos(phase)) * 0.5f;
        }
    }
}
