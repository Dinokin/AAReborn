using Track = AAReborn.Formats.Original.CharacterPose.Track;
using TrackMode = AAReborn.Formats.Original.CharacterPose.TrackMode;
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

    private Timeline _timeline = null!;
    private Timeline? _skirtTimeline;
    private Node3D _model = null!;
    private Skeleton3D _rig = null!;
    private CharacterRig _bodyRig = null!;
    private readonly List<KeyValuePair<string, int>> _outfitSkirtBones = [];
    private Node3D[] _attachments = [];
    private string[] _boneNames = [];
    private ulong _boneNamesVersion = ulong.MaxValue;
    private Transform3D _initialNeckInverse;
    private Transform3D _headAdjustment = Transform3D.Identity;
    private bool _editorAnimation;
    private CharacterModel.ConversationPose _pose = null!;
    private CharacterPhysics _physics = null!;
    private CharacterConversationFace? _face;
    private int _appliedClip;
    private CondomPackage? _condomPackage;
    private readonly Dictionary<string, Transform3D> _skirtLocals = new(StringComparer.Ordinal);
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
            _bodyRig = rig.Body,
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
        _skirtTimeline.Sample(_skirtLocals);
        foreach (var outfit in _bodyRig.OutfitRigs)
            foreach (var pair in outfit.LocalBones)
                if (_skirtLocals.ContainsKey(pair.Key))
                    _outfitSkirtBones.Add(pair);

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
        if (_photoOverrides.Count > 0)
        {
            // Restore bones outside the animation before resampling, unless physics or a rig rebuild replaced their pose.
            if (_boneNamesVersion == _rig.GetVersion())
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
        _timeline.Sample(_pose.Locals);
        _pose.Fit(_rig.GetVersion());
        if (PhotoJoints is not null)
        {
            foreach (var (bone, adjustment) in PhotoJoints)
            {
                int index = _rig.FindBone(bone);
                if (index >= 0 && _rig.GetBoneParent(index) < 0)
                    continue;
                if (!_pose.Locals.TryGetValue(bone, out var local))
                {
                    if (index < 0)
                        continue;
                    local = _rig.GetBoneRest(index);
                }
                _pose.Locals[bone] = local * adjustment;
            }
        }
        // DEVIATION: AA2Edit breathes in most poses. Creator holds the pose steady for editing.
        if (!_editorAnimation)
            ApplyBreathing(delta);
        _face?.ConstrainNeck(_pose, delta);
        var frames = _pose.Map();

        if (rebuildPhysics || _appliedClip != _timeline.CurrentClip)
        {
            if (!_editorAnimation)
                _physics.ConversationSkirtFrontWriteback = WritesFrontSkirt(_timeline.CurrentClip);

            // DEVIATION: 0x472290 resets skirt bodies by tag when restoring write-back; Reborn uses its full BPS rebuild after the crossfade. Reason: rebind joints and reset velocities in the completed pose.
            _physics.RebuildForPose(
                () =>
            {
                _rig.ResetBonePoses();
                ApplyFrames(frames, resetPoses: true);
            });
        }
        else
        {
            if (resetPoses)
                _rig.ResetBonePoses();

            ApplyFrames(frames, resetPoses);
        }
        UpdateCondomPackage();

        _appliedClip = _timeline.CurrentClip;
        _model.SetMeta("animation_clip", _timeline.CurrentClip);
        _model.SetMeta("animation_frame", _timeline.Frame);
    }

    private void UpdateCondomPackage()
    {
        if (_condomPackage is not { } package)
            return;

        if ((CondomPackageClip)_timeline.CurrentClip is CondomPackageClip.Show or CondomPackageClip.ShowAlternate)
        {
            package.Motion.Sample(_timeline.Frame, _pose.Locals);
            if (_pose.Locals.TryGetValue(package.MotionFrame, out var pose))
            {
                package.Model.Transform = pose;
                package.Model.Show();
                return;
            }
        }

        package.Model.Hide();
    }

    private void ApplyFrames(Dictionary<string, Transform3D> frames, bool resetPoses)
    {
        var boneNames = RigBoneNames();
        for (int bone = 0; bone < boneNames.Length; bone++)
        {
            string boneName = boneNames[bone];
            if (!frames.TryGetValue(boneName, out var bonePose))
            {
                continue;
            }

            int parentBoneIndex = _rig.GetBoneParent(bone);
            if (parentBoneIndex >= 0)
            {
                string parentName = boneNames[parentBoneIndex];
                if (!frames.TryGetValue(parentName, out var parentPose))
                {
                    parentPose = _rig.GetBoneGlobalPose(parentBoneIndex);
                }

                bonePose = parentPose.AffineInverse() * bonePose;
            }
            _physics.SetAnimationBonePose(_rig, bone, bonePose, writePhysicsBone: true);
        }

        ApplySkirtFrames(resetPoses);
        if (PhotoJoints is { Count: > 0 })
        {
            foreach (var (name, offset) in PhotoJoints)
            {
                int bone = _rig.FindBone(name);
                if (bone < 0 || offset == Transform3D.Identity || _rig.GetBoneParent(bone) >= 0 && frames.ContainsKey(name))
                    continue;

                var basePose = _rig.GetBonePose(bone);
                _rig.SetBonePose(bone, basePose * offset);
                _photoOverrides.Add(new(bone, basePose, _rig.GetBonePose(bone)));
            }
        }
        if (frames.TryGetValue("a01_J_Neck_03", out var neck))
        {
            if (_photoOverrides.Count > 0 && _rig.FindBone("a01_J_Neck_03") is >= 0 and var neckIndex)
                neck = _rig.GetBoneGlobalPose(neckIndex);
            Node3D[] headAttachments = _attachments;
            Transform3D headDelta = neck * _initialNeckInverse * _headAdjustment;
            CharacterModel.MoveHead(headAttachments, headDelta, resetPoses);
            if (resetPoses && PhotoJoints is not null)
                _face?.ApplyEditorGaze();
        }
    }

    private string[] RigBoneNames()
    {
        ulong rigVersion = _rig.GetVersion();
        if (rigVersion != _boneNamesVersion)
        {
            _boneNames = new string[_rig.GetBoneCount()];
            for (int bone = 0; bone < _boneNames.Length; bone++)
                _boneNames[bone] = _rig.GetBoneName(bone);

            foreach (var outfit in _bodyRig.OutfitRigs)
                foreach (var (name, bone) in outfit.LocalBones)
                    _boneNames[bone] = name;

            _boneNamesVersion = rigVersion;
        }

        return _boneNames;
    }

    private void ApplySkirtFrames(bool resetPoses)
    {
        if (_skirtTimeline is not { } skirtTimeline)
            return;

        skirtTimeline.Sample(_skirtLocals);
        foreach (var (name, pose) in _skirtLocals)
        {
            int bone = _rig.FindBone(name);
            if (bone >= 0)
                _physics.SetAnimationBonePose(_rig, bone, pose, writePhysicsBone: resetPoses);
        }
        foreach (var (name, bone) in _outfitSkirtBones)
            if (_skirtLocals.TryGetValue(name, out var pose))
                _physics.SetAnimationBonePose(_rig, bone, pose, writePhysicsBone: resetPoses);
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

        int bone = _rig.FindBone(BreathingSpineBone);
        if (bone < 0 || !_model.IsInsideTree() || _model.GetViewport().GetCamera3D() is not { } camera)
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
        var rest = _rig.GetBoneRest(bone);
        var spine = _pose.Locals.GetValueOrDefault(BreathingSpineBone, rest);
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
        private readonly Track[] _tracks;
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

            _tracks = CharacterPose.ReadTracks(animationBytes, 0, "Invalid conversation XA track count.").ToArray();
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

        internal void Sample(Dictionary<string, Transform3D> localFrames)
        {
            localFrames.Clear();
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
            foreach (var track in _tracks)
            {
                var pose = Evaluate(track, _currentPlayback.Frame);
                if (_queued is { } incoming)
                {
                    var incomingPose = Evaluate(track, incoming.Frame);
                    pose = pose.InterpolateWith(incomingPose, crossfadeWeight);
                }

                localFrames[track.Name] = pose;
            }
        }

        private Transform3D Evaluate(Track track, float frame)
        {
            int lower, upper;
            int lastIndex = track.KeyCount - 1;
            if (track.KeyCount == 1)
            {
                lower = upper = 0;
            }
            else if (ReadKeyFrameIndex(track, lastIndex) < track.KeyCount)
            {
                int lowerDenseKeyIndex = (int)frame;
                int lowerKeyMaximum = track.KeyCount - 1;
                lower = Math.Clamp(lowerDenseKeyIndex, 0, lowerKeyMaximum);
                int upperDenseKeyIndex = (int)frame + 1;
                int upperKeyMaximum = track.KeyCount - 1;
                upper = Math.Clamp(upperDenseKeyIndex, 0, upperKeyMaximum);
            }
            else
            {
                // Native sparse-key selection deliberately extrapolates outside the range.
                int lowerSearchFrame = (int)frame;
                lower = Lower(track, lowerSearchFrame);
                int upperSearchFrame = (int)frame + 1;
                upper = Upper(track, upperSearchFrame);
            }
            int lowerKeyByteOffset = track.KeyOffset(lower);
            int upperKeyByteOffset = track.KeyOffset(upper);
            int lowerFrameIndex = CharacterPose.ReadKeyFrame(_animationBytes.AsSpan(lowerKeyByteOffset));
            int upperFrameIndex = CharacterPose.ReadKeyFrame(_animationBytes.AsSpan(upperKeyByteOffset));
            float blend = lowerFrameIndex == upperFrameIndex ? 0 : (frame - lowerFrameIndex) / (upperFrameIndex - lowerFrameIndex);
            switch (track.TransformEncoding)
            {
                case TrackMode.Basis:
                    return EvaluateBasis(lowerKeyByteOffset, upperKeyByteOffset, blend);
                case TrackMode.Euler:
                    return EvaluateEuler(lowerKeyByteOffset, upperKeyByteOffset, blend);
                case TrackMode.Quaternion:
                default:
                    return EvaluateQuaternion(lowerKeyByteOffset, upperKeyByteOffset, blend);
            }
        }

        private static float CosineWeight(float weight)
        {
            float phase = Mathf.Pi * weight;

            return (1 - Mathf.Cos(phase)) * 0.5f;
        }

        private Transform3D EvaluateBasis(int firstKeyByteOffset, int lastKeyByteOffset, float blend)
        {
            var first = new Transform3D(CharacterPose.ReadBasisKey(_animationBytes.AsSpan(firstKeyByteOffset)), Vector3.Zero);
            var last = new Transform3D(CharacterPose.ReadBasisKey(_animationBytes.AsSpan(lastKeyByteOffset)), Vector3.Zero);

            return first.InterpolateWith(last, blend);
        }

        private Transform3D EvaluateEuler(int firstKeyByteOffset, int lastKeyByteOffset, float blend)
        {
            var first = CharacterPose.ReadEulerKey(_animationBytes.AsSpan(firstKeyByteOffset));
            var last = CharacterPose.ReadEulerKey(_animationBytes.AsSpan(lastKeyByteOffset));
            var translation = first.Position.Lerp(last.Position, blend);
            var euler = first.Rotation.Lerp(last.Rotation, blend);
            var scale = first.Scale.Lerp(last.Scale, blend);
            var pivot = first.Pivot.Lerp(last.Pivot, blend);
            var basis = new Basis(Vector3.Back, euler.Z) * new Basis(Vector3.Up, euler.Y) *
                new Basis(Vector3.Right, euler.X) * Basis.FromScale(scale);

            return new(basis, translation + pivot - basis * pivot);
        }

        private Transform3D EvaluateQuaternion(int firstKeyByteOffset, int lastKeyByteOffset, float blend)
        {
            var first = CharacterPose.ReadQuaternionKey(_animationBytes.AsSpan(firstKeyByteOffset));
            var last = CharacterPose.ReadQuaternionKey(_animationBytes.AsSpan(lastKeyByteOffset));
            var rotation = first.Rotation.Normalized().Slerp(last.Rotation.Normalized(), blend).Normalized();
            var basis = new Basis(rotation) * Basis.FromScale(first.Scale.Lerp(last.Scale, blend));

            return new(basis, first.Position.Lerp(last.Position, blend));
        }

        private int Lower(Track track, int frame)
        {
            int low = 0, high = track.KeyCount - 1;
            while (low + 1 < high)
            {
                int middle = (low + high) >> 1;
                int keyFrameIndex = ReadKeyFrameIndex(track, middle);
                if (keyFrameIndex == frame)
                {
                    return middle;
                }

                if (keyFrameIndex > frame)
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            return ReadKeyFrameIndex(track, high) == frame ? high : low;
        }

        private int Upper(Track track, int frame)
        {
            int low = 0, high = track.KeyCount - 1;
            while (low + 1 < high)
            {
                int middle = (low + high) >> 1;
                if (ReadKeyFrameIndex(track, middle) > frame)
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            return ReadKeyFrameIndex(track, low) == frame ? low : high;
        }

        private int ReadKeyFrameIndex(Track track, int keyIndex)
        {
            int keyByteOffset = track.KeyOffset(keyIndex);

            return CharacterPose.ReadKeyFrame(_animationBytes.AsSpan(keyByteOffset));
        }
    }
}
