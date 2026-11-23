using System.Buffers.Binary;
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
    private const float DegreesPerRevolution = 360f;
    private const float RadiansPerDegree = 0.01745329238474369f;

    private Timeline _timeline = null!;
    private Node3D _model = null!;
    private Skeleton3D _rig = null!;
    private Node3D[] _attachments = [];
    private Transform3D _initialNeckInverse;
    private Transform3D _headAdjustment = Transform3D.Identity;
    private bool _breathingEnabled = true;
    private bool _editorAnimation;
    private Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>> _mapFrames = null!;
    private Func<int, bool>? _isDynamicBone;
    private Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>, double, bool>? _constraints;
    private Action<Action>? _rebuildPhysics;
    private int _appliedClip;
    private readonly Dictionary<string, Transform3D> _locals = new(StringComparer.Ordinal);
    // Conversation setup 0x4498D4..0x44992E draws period and initial clock
    // independently as rand()%2001+3000; the native CRT rand returns 15 bits.
    private int _breathingPeriodMilliseconds = MinimumBreathingPeriodMilliseconds + CampusRandom.Draw() % BreathingPeriodRange;
    private double _breathingClockMilliseconds = MinimumBreathingPeriodMilliseconds + CampusRandom.Draw() % BreathingPeriodRange;

    internal static CharacterConversationAnimation Create(
        Node3D model,
        Skeleton3D rig,
        Node3D[] attachments,
        Transform3D initialNeck,
        byte[] xa,
        int initialClip,
        Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>> mapFrames,
        Func<int, bool>? isDynamicBone = null,
        Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>, double, bool>? constraints = null,
        Action<Action>? rebuildPhysics = null,
        bool editorAnimation = false)
    {
        var animation = new CharacterConversationAnimation
        {
            Name = "ConversationAnimation",
            // Authored motion drives fixed BPS anchors before BPS (0) and TTY (10).
            ProcessPhysicsPriority = PhysicsPriority,
            _timeline = new Timeline(xa, initialClip),
            _model = model,
            _rig = rig,
            _attachments = attachments,
            _initialNeckInverse = initialNeck.AffineInverse(),
            _mapFrames = mapFrames,
            _isDynamicBone = isDynamicBone,
            _constraints = constraints,
            _rebuildPhysics = rebuildPhysics,
            _appliedClip = initialClip,
            _editorAnimation = editorAnimation,
        };
        model.AddChild(animation);

        return animation;
    }

    internal void SelectClip(int clip)
    {
        if (_timeline.SelectClip(clip, immediate: _editorAnimation))
        {
            _model.SetMeta("preview_clip", clip);
            if (_editorAnimation)
            {
                _PhysicsProcess(0);
            }
        }
    }

    internal void SetBreathing(bool enabled)
    {
        _breathingEnabled = enabled;
        _PhysicsProcess(0);
    }

    internal void KeepBreathingPhase(CharacterConversationAnimation previous)
    {
        _breathingPeriodMilliseconds = previous._breathingPeriodMilliseconds;
        _breathingClockMilliseconds = previous._breathingClockMilliseconds;
    }

    internal void RefreshPose()
    {
        _PhysicsProcess(0);
    }

    internal void RefreshAttachments(Node3D[] attachments, Transform3D headAdjustment)
    {
        _attachments = attachments;
        _headAdjustment = headAdjustment;
        _PhysicsProcess(0);
    }

    public override void _PhysicsProcess(double delta)
    {
        _timeline.Advance(delta);
        _timeline.Sample(_locals);
        // The owner applies figure fitting before composing the original XX frame tree.
        var frames = _mapFrames(_locals);
        frames = ApplyBreathing(delta, frames);
        if (_constraints?.Invoke(_locals, frames, delta) == true)
        {
            frames = _mapFrames(_locals);
        }

        if (_appliedClip != _timeline.CurrentClip && _rebuildPhysics is { } rebuild)
        {
            // 472290 -> 50B770 resets secondary bodies on a body-clip change.
            // Rebind in the completed pose so old velocities/joint anchors cannot
            // keep colliding after a crossfade. Ordinary motion keeps simulating.
            rebuild(
                () =>
            {
                _rig.ResetBonePoses();
                ApplyFrames(frames, resetPoses: true);
            });
        }
        else
        {
            ApplyFrames(frames, resetPoses: false);
        }

        _appliedClip = _timeline.CurrentClip;
        _model.SetMeta("animation_clip", _timeline.CurrentClip);
        _model.SetMeta("animation_frame", _timeline.Frame);
    }

    private void ApplyFrames(Dictionary<string, Transform3D> frames, bool resetPoses)
    {
        for (int bone = 0; bone < _rig.GetBoneCount(); bone++)
        {
            // Preserve BPS output between ticks; the simulation owns these local poses.
            // TTY bones still receive the authored base pose and are solved afterwards.
            if (!resetPoses && _isDynamicBone?.Invoke(bone) == true)
            {
                continue;
            }
            string boneName = _rig.GetBoneName(bone);
            if (!frames.TryGetValue(boneName, out var bonePose))
            {
                continue;
            }

            int parentBoneIndex = _rig.GetBoneParent(bone);
            if (parentBoneIndex >= 0)
            {
                string parentName = _rig.GetBoneName(parentBoneIndex);
                if (!frames.TryGetValue(parentName, out var parentPose))
                {
                    parentPose = _rig.GetBoneGlobalPose(parentBoneIndex);
                }

                bonePose = parentPose.AffineInverse() * bonePose;
            }
            _rig.SetBonePose(bone, bonePose);
        }
        if (frames.TryGetValue("a01_J_Neck_03", out var neck))
        {
            global::Godot.Node3D[] headAttachments = _attachments;
            global::Godot.Transform3D headDelta = neck * _initialNeckInverse * _headAdjustment;
            CharacterModel.MoveHead(headAttachments, headDelta, resetPoses);
        }
    }

    private Dictionary<string, Transform3D> ApplyBreathing(double delta, Dictionary<string, Transform3D> frames)
    {
        // 0x44A710 disables its mode-2 extra matrix for these native body clips.
        int clip = _timeline.CurrentClip;
        if (!_breathingEnabled || (!_editorAnimation && SuppressesBreathing(clip)) || !frames.TryGetValue("Null_kao", out var reference))
        {
            return frames;
        }

        int bone = _rig.FindBone("a01_J_Spin_020");
        if (bone < 0 || !_model.IsInsideTree() || _model.GetViewport().GetCamera3D() is not { } camera)
        {
            return frames;
        }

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
            distance,
            suppressForClip: !_editorAnimation);
        var rest = _rig.GetBoneRest(bone);
        var spine = _locals.GetValueOrDefault("a01_J_Spin_020", rest);
        // Native row-vector G=A*(L*P) becomes parent*local*extra in Godot.
        // Apply the extra local Y translation through the authored local basis.
        spine.Origin += spine.Basis * new Vector3(0, breathingYOffset, 0);
        _locals["a01_J_Spin_020"] = spine;

        return _mapFrames(_locals);
    }

    internal static float BreathingOffset(
        int clip,
        double clockMilliseconds,
        int periodMilliseconds,
        float distance,
        bool suppressForClip = true)
    {
        if (suppressForClip && SuppressesBreathing(clip) || periodMilliseconds <= 0)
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
        private enum TrackMode
        {
            Quaternion = 0,
            Basis = 1,
            Euler = 2
        }

        private enum Easing : byte
        {
            Linear = 0,
            QuadraticIn = 1,
            QuadraticOut = 2,
            Cosine = 3
        }

        private const int AnimationHeaderBytes = 10;
        private const int MaximumTrackCount = 8192;
        private const int ClipDurationOffset = 0x40;
        private const int ClipStartOffset = 0x48;
        private const int ClipEndOffset = 0x4c;
        private const int ClipLoopOffset = 0x50;
        private const int ClipLoopLimitOffset = 0x51;
        private const int ClipTransitionOffset = 0x52;
        private const int ClipNextOffset = 0x53;
        private const int ClipReverseOffset = 0x57;
        private const int ClipFadeOffset = 0x58;
        private const int ClipEasingOffset = 0x5c;
        private const int FirstKeyValueOffset = sizeof(int);
        private const int VectorBytes = 3 * sizeof(float);
        private const int SecondKeyValueOffset = FirstKeyValueOffset + VectorBytes;
        private const int ThirdKeyValueOffset = SecondKeyValueOffset + VectorBytes;
        private const int FourthKeyValueOffset = ThirdKeyValueOffset + VectorBytes;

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

        private readonly record struct Track(
            string Name,
            int KeysByteOffset,
            int KeyCount,
            TrackMode TransformEncoding);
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

        internal Timeline(byte[] animationBytes, int initialClip)
        {
            if (!CharacterPose.IsAnimationOnly(animationBytes) || !CharacterPose.IsClipIndex(initialClip))
            {
                throw new InvalidDataException("Invalid conversation XA animation.");
            }

            _animationBytes = animationBytes;
            for (int clipSlot = 0; clipSlot < _clips.Length; clipSlot++)
            {
                int clipByteOffset = AnimationHeaderBytes + clipSlot * CharacterPose.ClipSize;
                int durationOffset = clipByteOffset + ClipDurationOffset;
                float duration = Float(durationOffset);
                int startOffset = clipByteOffset + ClipStartOffset;
                float startFrame = Float(startOffset);
                int endOffset = clipByteOffset + ClipEndOffset;
                float endFrame = Float(endOffset);
                if (!float.IsFinite(duration) || !float.IsFinite(startFrame) || !float.IsFinite(endFrame) || duration < 0 || startFrame < 0 || endFrame < startFrame)
                {
                    throw new InvalidDataException("Invalid conversation XA clip range or duration.");
                }

                bool loop = animationBytes[clipByteOffset + ClipLoopOffset] == 1;
                byte loopLimit = animationBytes[clipByteOffset + ClipLoopLimitOffset];
                bool transitionAtEnd = animationBytes[clipByteOffset + ClipTransitionOffset] == 1;
                int nextOffset = clipByteOffset + ClipNextOffset;
                int nextClip = Int(nextOffset);
                bool reverse = animationBytes[clipByteOffset + ClipReverseOffset] == 1;
                int fadeOffset = clipByteOffset + ClipFadeOffset;
                var fadeField = animationBytes.AsSpan(fadeOffset, sizeof(uint));
                uint fadeMilliseconds = BinaryPrimitives.ReadUInt32LittleEndian(fadeField);
                var easing = (Easing)animationBytes[clipByteOffset + ClipEasingOffset];
                _clips[clipSlot] = new Clip(
                    duration,
                    startFrame,
                    endFrame,
                    loop,
                    loopLimit,
                    transitionAtEnd,
                    nextClip,
                    reverse,
                    fadeMilliseconds,
                    easing);
            }

            using var stream = new MemoryStream(animationBytes, writable: false);
            using var reader = new BinaryReader(stream);
            stream.Position = AnimationHeaderBytes + CharacterPose.ClipCount * CharacterPose.ClipSize;
            int trackCount = reader.ReadInt32();
            if (trackCount is < 0 or > MaximumTrackCount)
            {
                throw new InvalidDataException("Invalid conversation XA track count.");
            }

            var tracks = new List<Track>(trackCount);
            for (int trackIndex = 0; trackIndex < trackCount; trackIndex++)
            {
                var (name, keys, rawTransformEncoding) = CharacterPose.ReadTrackHeader(reader);
                if (keys > 0)
                {
                    global::System.Collections.Generic.List<global::AAReborn.Characters.Rendering.Shared.CharacterConversationAnimation.Timeline.Track> animationTracks = tracks;
                    string boneName = name;
                    int keysByteOffset = (int)stream.Position;
                    var trackMode = (TrackMode)rawTransformEncoding;
                    global::AAReborn.Characters.Rendering.Shared.CharacterConversationAnimation.Timeline.Track trackDescriptor = new Track(
                        boneName,
                        keysByteOffset,
                        keys,
                        trackMode);
                    animationTracks.Add(trackDescriptor);
                }

                stream.Position += keys * (long)CharacterPose.KeySize;
            }
            _tracks = tracks.ToArray();
            _currentPlayback = new ClipPlaybackState(initialClip, _clips[initialClip].InitialFrame);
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
                global::AAReborn.Characters.Rendering.Shared.CharacterConversationAnimation.Timeline.Track lowerTrack = track;
                int lowerSearchFrame = (int)frame;
                lower = Lower(lowerTrack, lowerSearchFrame);
                global::AAReborn.Characters.Rendering.Shared.CharacterConversationAnimation.Timeline.Track upperTrack = track;
                int upperSearchFrame = (int)frame + 1;
                upper = Upper(upperTrack, upperSearchFrame);
            }
            int lowerKeyByteOffset = track.KeysByteOffset + lower * CharacterPose.KeySize;
            int upperKeyByteOffset = track.KeysByteOffset + upper * CharacterPose.KeySize;
            int lowerFrameIndex = Int(lowerKeyByteOffset), upperFrameIndex = Int(upperKeyByteOffset);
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
            int firstBasisXByteOffset = firstKeyByteOffset + FirstKeyValueOffset;
            global::Godot.Vector3 firstBasisX = Vector(firstBasisXByteOffset);
            int firstBasisYByteOffset = firstKeyByteOffset + SecondKeyValueOffset;
            global::Godot.Vector3 firstBasisY = Vector(firstBasisYByteOffset);
            int firstBasisZByteOffset = firstKeyByteOffset + ThirdKeyValueOffset;
            global::Godot.Vector3 firstBasisZ = Vector(firstBasisZByteOffset);
            global::Godot.Basis firstBasis = new Basis(firstBasisX, firstBasisY, firstBasisZ);
            var firstTransform = new Transform3D(firstBasis, Vector3.Zero);
            int lastBasisXByteOffset = lastKeyByteOffset + FirstKeyValueOffset;
            global::Godot.Vector3 lastBasisX = Vector(lastBasisXByteOffset);
            int lastBasisYByteOffset = lastKeyByteOffset + SecondKeyValueOffset;
            global::Godot.Vector3 lastBasisY = Vector(lastBasisYByteOffset);
            int lastBasisZByteOffset = lastKeyByteOffset + ThirdKeyValueOffset;
            global::Godot.Vector3 lastBasisZ = Vector(lastBasisZByteOffset);
            global::Godot.Basis lastBasis = new Basis(lastBasisX, lastBasisY, lastBasisZ);
            var last = new Transform3D(lastBasis, Vector3.Zero);

            return firstTransform.InterpolateWith(last, blend);
        }

        private Transform3D EvaluateEuler(int firstKeyByteOffset, int lastKeyByteOffset, float blend)
        {
            int firstTranslationOffset = firstKeyByteOffset + FirstKeyValueOffset;
            var firstTranslation = Vector(firstTranslationOffset);
            int lastTranslationOffset = lastKeyByteOffset + FirstKeyValueOffset;
            var lastTranslation = Vector(lastTranslationOffset);
            var translation = firstTranslation.Lerp(lastTranslation, blend);
            int firstEulerOffset = firstKeyByteOffset + SecondKeyValueOffset;
            var firstEuler = Vector(firstEulerOffset);
            int lastEulerOffset = lastKeyByteOffset + SecondKeyValueOffset;
            var lastEuler = Vector(lastEulerOffset);
            var euler = firstEuler.Lerp(lastEuler, blend);
            int firstScaleOffset = firstKeyByteOffset + ThirdKeyValueOffset;
            var firstScale = Vector(firstScaleOffset);
            int lastScaleOffset = lastKeyByteOffset + ThirdKeyValueOffset;
            var lastScale = Vector(lastScaleOffset);
            var scale = firstScale.Lerp(lastScale, blend);
            int firstPivotOffset = firstKeyByteOffset + FourthKeyValueOffset;
            var firstPivot = Vector(firstPivotOffset);
            int lastPivotOffset = lastKeyByteOffset + FourthKeyValueOffset;
            var lastPivot = Vector(lastPivotOffset);
            var pivot = firstPivot.Lerp(lastPivot, blend);
            var basis = new Basis(Vector3.Back, euler.Z) * new Basis(Vector3.Up, euler.Y) *
                new Basis(Vector3.Right, euler.X) * Basis.FromScale(scale);

            global::Godot.Basis transformBasis = basis;
            global::Godot.Vector3 pivotAdjustedOrigin = translation + pivot - basis * pivot;

            return new Transform3D(transformBasis, pivotAdjustedOrigin);
        }

        private Transform3D EvaluateQuaternion(int firstKeyByteOffset, int lastKeyByteOffset, float blend)
        {
            int firstRotationOffset = firstKeyByteOffset + FirstKeyValueOffset;
            var firstRotation = Rotation(firstRotationOffset);
            int lastRotationOffset = lastKeyByteOffset + FirstKeyValueOffset;
            var lastRotation = Rotation(lastRotationOffset);
            var rotation = firstRotation.Slerp(lastRotation, blend).Normalized();

            var rotationBasis = new Basis(rotation);
            int firstScaleOffset = firstKeyByteOffset + FourthKeyValueOffset;
            var firstScale = Vector(firstScaleOffset);
            int lastScaleOffset = lastKeyByteOffset + FourthKeyValueOffset;
            var lastScale = Vector(lastScaleOffset);
            var scale = firstScale.Lerp(lastScale, blend);
            var scaleBasis = Basis.FromScale(scale);
            global::Godot.Basis transformBasis = rotationBasis * scaleBasis;
            int firstTranslationOffset = firstKeyByteOffset + ThirdKeyValueOffset;
            var firstTranslation = Vector(firstTranslationOffset);
            int lastTranslationOffset = lastKeyByteOffset + ThirdKeyValueOffset;
            var lastTranslation = Vector(lastTranslationOffset);
            var translation = firstTranslation.Lerp(lastTranslation, blend);
            global::Godot.Vector3 interpolatedTranslation = translation;

            return new Transform3D(transformBasis,
                interpolatedTranslation);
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
            int keyByteOffset = track.KeysByteOffset + keyIndex * CharacterPose.KeySize;

            return Int(keyByteOffset);
        }

        private int Int(int byteOffset)
        {
            var integerBytes = _animationBytes.AsSpan(byteOffset, sizeof(int));

            return BinaryPrimitives.ReadInt32LittleEndian(integerBytes);
        }

        private float Float(int byteOffset)
        {
            var floatBytes = _animationBytes.AsSpan(byteOffset, sizeof(float));

            return BinaryPrimitives.ReadSingleLittleEndian(floatBytes);
        }

        private Vector3 Vector(int byteOffset)
        {
            float vectorX = Float(byteOffset);
            int yByteOffset = byteOffset + 4;
            float vectorY = Float(yByteOffset);
            int zByteOffset = byteOffset + 8;
            float vectorZ = Float(zByteOffset);

            return new(vectorX, vectorY, vectorZ);
        }

        private Quaternion Rotation(int byteOffset)
        {
            float x = Float(byteOffset);
            int yOffset = byteOffset + sizeof(float);
            float y = Float(yOffset);
            int zOffset = byteOffset + 2 * sizeof(float);
            float z = Float(zOffset);
            int wOffset = byteOffset + 3 * sizeof(float);
            float w = Float(wOffset);

            return new Quaternion(
                x,
                y,
                z,
                w).Normalized();
        }
    }
}
