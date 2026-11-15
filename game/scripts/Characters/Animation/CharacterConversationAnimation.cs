using System.Buffers.Binary;
using Godot;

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
    private bool _paused;
    private bool _editorAnimation;
    private Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>> _mapFrames = null!;
    private Func<int, bool>? _isDynamicBone;
    private Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>, double, bool>? _constraints;
    private Action<Action>? _rebuildPhysics;
    private int _appliedClip;
    private readonly Dictionary<string, Transform3D> _locals = new(StringComparer.Ordinal);
    // Conversation setup 0x4498D4..0x44992E draws period and initial clock
    // independently as rand()%2001+3000; the native CRT rand returns 15 bits.
    private readonly int _breathingPeriodMilliseconds = MinimumBreathingPeriodMilliseconds + CampusRandom.Shared.Draw() % BreathingPeriodRange;
    private double _breathingClockMilliseconds = MinimumBreathingPeriodMilliseconds + CampusRandom.Shared.Draw() % BreathingPeriodRange;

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

    internal void SetPaused(bool paused)
    {
        _paused = paused;
    }

    internal void RefreshAttachments(Node3D[] attachments, Transform3D headAdjustment)
    {
        _attachments = attachments;
        _headAdjustment = headAdjustment;
        _PhysicsProcess(0);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_paused)
        {
            delta = 0;
        }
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
            if (!frames.TryGetValue(boneName, out var target))
            {
                continue;
            }

            int parent = _rig.GetBoneParent(bone);
            if (parent >= 0)
            {
                string parentName = _rig.GetBoneName(parent);
                if (!frames.TryGetValue(parentName, out var parentPose))
                {
                    parentPose = _rig.GetBoneGlobalPose(parent);
                }

                target = parentPose.AffineInverse() * target;
            }
            _rig.SetBonePose(bone, target);
        }
        if (frames.TryGetValue("a01_J_Neck_03", out var neck))
        {
            global::Godot.Node3D[] computedAttachments = _attachments;
            global::Godot.Transform3D computedHeadDelta = neck * _initialNeckInverse * _headAdjustment;
            CharacterModel.MoveHead(computedAttachments, computedHeadDelta, resetPoses);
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
        float offset = BreathingOffset(
            clip,
            _breathingClockMilliseconds,
            _breathingPeriodMilliseconds,
            distance,
            suppressForClip: !_editorAnimation);
        var rest = _rig.GetBoneRest(bone);
        var spine = _locals.GetValueOrDefault("a01_J_Spin_020", rest);
        // Native row-vector G=A*(L*P) becomes parent*local*extra in Godot.
        // Apply the extra local Y translation through the authored local basis.
        spine.Origin += spine.Basis * new Vector3(0, offset, 0);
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
        private const int MaximumTracks = 8192;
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
            float Start,
            float End,
            bool Loop,
            byte LoopLimit,
            bool TransitionAtEnd,
            int Next,
            bool Reverse,
            uint FadeMilliseconds,
            Easing Easing)
        {
            internal float InitialFrame
            {
                get
                {
                    return Reverse ? End : Start;
                }
            }
        }

        private readonly record struct Track(
            string Name,
            int Offset,
            int Count,
            TrackMode Mode);
        private sealed class State(int clip, float frame)
        {
            internal readonly int Clip = clip;
            internal float Frame = frame;
            internal byte Loops;
        }

        private readonly byte[] _bytes;
        private readonly Clip[] _clips = new Clip[CharacterPose.ClipCount];
        private readonly Track[] _tracks;
        private State _current;
        private State? _queued;
        private double _fadeElapsed;

        internal int CurrentClip
        {
            get
            {
                return _current.Clip;
            }
        }

        internal float Frame
        {
            get
            {
                return _current.Frame;
            }
        }

        internal Timeline(byte[] bytes, int initialClip)
        {
            if (!CharacterPose.IsAnimationOnly(bytes) || !CharacterPose.IsClipIndex(initialClip))
            {
                throw new InvalidDataException("Invalid conversation XA animation.");
            }

            _bytes = bytes;
            for (int index = 0; index < _clips.Length; index++)
            {
                int offset = AnimationHeaderBytes + index * CharacterPose.ClipSize;
                int durationOffset = offset + ClipDurationOffset;
                float duration = Float(durationOffset);
                int startOffset = offset + ClipStartOffset;
                float start = Float(startOffset);
                int endOffset = offset + ClipEndOffset;
                float end = Float(endOffset);
                if (!float.IsFinite(duration) || !float.IsFinite(start) || !float.IsFinite(end) || duration < 0 || start < 0 || end < start)
                {
                    throw new InvalidDataException("Invalid conversation XA clip range or duration.");
                }

                bool loop = bytes[offset + ClipLoopOffset] == 1;
                byte loopLimit = bytes[offset + ClipLoopLimitOffset];
                bool transitionAtEnd = bytes[offset + ClipTransitionOffset] == 1;
                int nextOffset = offset + ClipNextOffset;
                int next = Int(nextOffset);
                bool reverse = bytes[offset + ClipReverseOffset] == 1;
                int fadeOffset = offset + ClipFadeOffset;
                var fadeField = bytes.AsSpan(fadeOffset, sizeof(uint));
                uint fadeMilliseconds = BinaryPrimitives.ReadUInt32LittleEndian(fadeField);
                var easing = (Easing)bytes[offset + ClipEasingOffset];
                _clips[index] = new Clip(
                    duration,
                    start,
                    end,
                    loop,
                    loopLimit,
                    transitionAtEnd,
                    next,
                    reverse,
                    fadeMilliseconds,
                    easing);
            }

            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream);
            stream.Position = AnimationHeaderBytes + CharacterPose.ClipCount * CharacterPose.ClipSize;
            int count = reader.ReadInt32();
            if (count is < 0 or > MaximumTracks)
            {
                throw new InvalidDataException("Invalid conversation XA track count.");
            }

            var tracks = new List<Track>(count);
            for (int index = 0; index < count; index++)
            {
                var (name, keys, mode) = CharacterPose.ReadTrackHeader(reader);
                if (keys > 0)
                {
                    global::System.Collections.Generic.List<global::CharacterConversationAnimation.Timeline.Track> receiverTracks = tracks;
                    string computedName16 = name;
                    int computedOffset15 = (int)stream.Position;
                    var trackMode = (TrackMode)mode;
                    global::CharacterConversationAnimation.Timeline.Track computedItem = new Track(
                        computedName16,
                        computedOffset15,
                        keys,
                        trackMode);
                    receiverTracks.Add(computedItem);
                }

                stream.Position += keys * (long)CharacterPose.KeySize;
            }
            _tracks = tracks.ToArray();
            _current = new State(initialClip, _clips[initialClip].InitialFrame);
        }

        internal bool SelectClip(int clip, bool immediate = false)
        {
            if (!CharacterPose.IsClipIndex(clip) || _queued?.Clip == clip || _queued is null && _current.Clip == clip)
            {
                return false;
            }

            var next = new State(clip, _clips[clip].InitialFrame);
            if (immediate || _clips[_current.Clip].FadeMilliseconds == 0)
            {
                _current = next;
                _queued = null;
            }
            else
            {
                _queued = next;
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
                AdvanceState(_current, seconds, fading: true);
                AdvanceState(incoming, seconds, fading: true);
                _fadeElapsed += seconds * MillisecondsPerSecond;
                if (_fadeElapsed >= _clips[_current.Clip].FadeMilliseconds)
                {
                    _current = incoming;
                    _queued = null;
                }
            }
            else if (AdvanceState(_current, seconds, fading: false))
            {
                SelectClip(_clips[_current.Clip].Next);
            }
        }

        private bool AdvanceState(State state, double seconds, bool fading)
        {
            var clip = _clips[state.Clip];
            float width = clip.End - clip.Start;
            if (clip.Duration == 0 || width == 0)
            {
                return false;
            }

            float delta = (float)(width * seconds / clip.Duration);
            state.Frame += clip.Reverse ? -delta : delta;
            bool ended = clip.Reverse ? state.Frame < clip.Start : state.Frame > clip.End;
            if (!ended)
            {
                return false;
            }

            if (!fading)
            {
                bool repeat = clip.Loop;
                if (clip.TransitionAtEnd)
                {
                    repeat = repeat && ++state.Loops < clip.LoopLimit;
                }

                if (repeat)
                {
                    // Preserve exact endpoint equality, as the native clock only wraps past it.
                    float repeats = clip.Reverse ? (clip.Start - state.Frame) / width : (state.Frame - clip.End) / width;
                    float roundedRepeats = MathF.Ceiling(repeats);
                    state.Frame += clip.Reverse ? roundedRepeats * width : -roundedRepeats * width;

                    return false;
                }
                if (clip.TransitionAtEnd && CharacterPose.IsClipIndex(clip.Next))
                {
                    return true;
                }
            }
            state.Frame = clip.Reverse ? clip.Start : clip.End;

            return false;
        }

        internal void Sample(Dictionary<string, Transform3D> output)
        {
            output.Clear();
            float weight = 0;
            if (_queued is not null)
            {
                float computedValue10 = (float)(_fadeElapsed / _clips[_current.Clip].FadeMilliseconds);
                weight = Mathf.Clamp(computedValue10, 0, 1);
                weight = _clips[_current.Clip].Easing switch
                {
                    Easing.Linear => weight,
                    Easing.QuadraticIn => weight * weight,
                    Easing.QuadraticOut => (2 - weight) * weight,
                    Easing.Cosine => CosineWeight(weight),
                    _ => weight,
                };
            }
            foreach (var track in _tracks)
            {
                var pose = Evaluate(track, _current.Frame);
                if (_queued is { } incoming)
                {
                    var incomingPose = Evaluate(track, incoming.Frame);
                    pose = pose.InterpolateWith(incomingPose, weight);
                }

                output[track.Name] = pose;
            }
        }

        private Transform3D Evaluate(Track track, float frame)
        {
            int lower, upper;
            int lastIndex = track.Count - 1;
            if (track.Count == 1)
            {
                lower = upper = 0;
            }
            else if (Index(track, lastIndex) < track.Count)
            {
                int computedValue11 = (int)frame;
                int computedMax = track.Count - 1;
                lower = Math.Clamp(computedValue11, 0, computedMax);
                int computedValue12 = (int)frame + 1;
                int computedMax2 = track.Count - 1;
                upper = Math.Clamp(computedValue12, 0, computedMax2);
            }
            else
            {
                // Native sparse-key selection deliberately extrapolates outside the range.
                global::CharacterConversationAnimation.Timeline.Track computedTrack3 = track;
                int computedFrame3 = (int)frame;
                lower = Lower(computedTrack3, computedFrame3);
                global::CharacterConversationAnimation.Timeline.Track computedTrack4 = track;
                int computedFrame4 = (int)frame + 1;
                upper = Upper(computedTrack4, computedFrame4);
            }
            int a = track.Offset + lower * CharacterPose.KeySize;
            int b = track.Offset + upper * CharacterPose.KeySize;
            int start = Int(a), end = Int(b);
            float blend = start == end ? 0 : (frame - start) / (end - start);
            switch (track.Mode)
            {
                case TrackMode.Basis:
                    return EvaluateBasis(a, b, blend);
                case TrackMode.Euler:
                    return EvaluateEuler(a, b, blend);
                case TrackMode.Quaternion:
                default:
                    return EvaluateQuaternion(a, b, blend);
            }
        }

        private static float CosineWeight(float weight)
        {
            float phase = Mathf.Pi * weight;

            return (1 - Mathf.Cos(phase)) * 0.5f;
        }

        private Transform3D EvaluateBasis(int a, int b, float blend)
        {
            int computedOffset19 = a + FirstKeyValueOffset;
            global::Godot.Vector3 computedColumn02 = Vector(computedOffset19);
            int computedOffset20 = a + SecondKeyValueOffset;
            global::Godot.Vector3 computedColumn12 = Vector(computedOffset20);
            int computedOffset21 = a + ThirdKeyValueOffset;
            global::Godot.Vector3 computedColumn22 = Vector(computedOffset21);
            global::Godot.Basis computedBasis = new Basis(computedColumn02, computedColumn12, computedColumn22);
            var first = new Transform3D(computedBasis, Vector3.Zero);
            int computedOffset22 = b + FirstKeyValueOffset;
            global::Godot.Vector3 computedColumn03 = Vector(computedOffset22);
            int computedOffset23 = b + SecondKeyValueOffset;
            global::Godot.Vector3 computedColumn13 = Vector(computedOffset23);
            int computedOffset24 = b + ThirdKeyValueOffset;
            global::Godot.Vector3 computedColumn23 = Vector(computedOffset24);
            global::Godot.Basis computedBasis2 = new Basis(computedColumn03, computedColumn13, computedColumn23);
            var last = new Transform3D(computedBasis2, Vector3.Zero);

            return first.InterpolateWith(last, blend);
        }

        private Transform3D EvaluateEuler(int a, int b, float blend)
        {
            int firstTranslationOffset = a + FirstKeyValueOffset;
            var firstTranslation = Vector(firstTranslationOffset);
            int lastTranslationOffset = b + FirstKeyValueOffset;
            var lastTranslation = Vector(lastTranslationOffset);
            var translation = firstTranslation.Lerp(lastTranslation, blend);
            int firstEulerOffset = a + SecondKeyValueOffset;
            var firstEuler = Vector(firstEulerOffset);
            int lastEulerOffset = b + SecondKeyValueOffset;
            var lastEuler = Vector(lastEulerOffset);
            var euler = firstEuler.Lerp(lastEuler, blend);
            int firstScaleOffset = a + ThirdKeyValueOffset;
            var firstScale = Vector(firstScaleOffset);
            int lastScaleOffset = b + ThirdKeyValueOffset;
            var lastScale = Vector(lastScaleOffset);
            var scale = firstScale.Lerp(lastScale, blend);
            int firstPivotOffset = a + FourthKeyValueOffset;
            var firstPivot = Vector(firstPivotOffset);
            int lastPivotOffset = b + FourthKeyValueOffset;
            var lastPivot = Vector(lastPivotOffset);
            var pivot = firstPivot.Lerp(lastPivot, blend);
            var basis = new Basis(Vector3.Back, euler.Z) * new Basis(Vector3.Up, euler.Y) *
                new Basis(Vector3.Right, euler.X) * Basis.FromScale(scale);

            global::Godot.Basis computedBasis3 = basis;
            global::Godot.Vector3 computedOrigin = translation + pivot - basis * pivot;

            return new Transform3D(computedBasis3, computedOrigin);
        }

        private Transform3D EvaluateQuaternion(int a, int b, float blend)
        {
            int firstRotationOffset = a + FirstKeyValueOffset;
            var firstRotation = Rotation(firstRotationOffset);
            int lastRotationOffset = b + FirstKeyValueOffset;
            var lastRotation = Rotation(lastRotationOffset);
            var rotation = firstRotation.Slerp(lastRotation, blend).Normalized();

            var rotationBasis = new Basis(rotation);
            int firstScaleOffset = a + FourthKeyValueOffset;
            var firstScale = Vector(firstScaleOffset);
            int lastScaleOffset = b + FourthKeyValueOffset;
            var lastScale = Vector(lastScaleOffset);
            var scale = firstScale.Lerp(lastScale, blend);
            var scaleBasis = Basis.FromScale(scale);
            global::Godot.Basis computedBasis4 = rotationBasis * scaleBasis;
            int firstTranslationOffset = a + ThirdKeyValueOffset;
            var firstTranslation = Vector(firstTranslationOffset);
            int lastTranslationOffset = b + ThirdKeyValueOffset;
            var lastTranslation = Vector(lastTranslationOffset);
            var translation = firstTranslation.Lerp(lastTranslation, blend);
            global::Godot.Vector3 computedOrigin2 = translation;

            return new Transform3D(computedBasis4,
                computedOrigin2);
        }

        private int Lower(Track track, int frame)
        {
            int low = 0, high = track.Count - 1;
            while (low + 1 < high)
            {
                int middle = (low + high) >> 1;
                int index = Index(track, middle);
                if (index == frame)
                {
                    return middle;
                }

                if (index > frame)
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            return Index(track, high) == frame ? high : low;
        }

        private int Upper(Track track, int frame)
        {
            int low = 0, high = track.Count - 1;
            while (low + 1 < high)
            {
                int middle = (low + high) >> 1;
                if (Index(track, middle) > frame)
                {
                    high = middle;
                }
                else
                {
                    low = middle;
                }
            }

            return Index(track, low) == frame ? low : high;
        }

        private int Index(Track track, int index)
        {
            int computedOffset = track.Offset + index * CharacterPose.KeySize;

            return Int(computedOffset);
        }

        private int Int(int offset)
        {
            var field = _bytes.AsSpan(offset, sizeof(int));

            return BinaryPrimitives.ReadInt32LittleEndian(field);
        }

        private float Float(int offset)
        {
            var field = _bytes.AsSpan(offset, sizeof(float));

            return BinaryPrimitives.ReadSingleLittleEndian(field);
        }

        private Vector3 Vector(int offset)
        {
            float computedX = Float(offset);
            int computedOffset16 = offset + 4;
            float computedY = Float(computedOffset16);
            int computedOffset17 = offset + 8;
            float computedZ = Float(computedOffset17);

            return new(computedX, computedY, computedZ);
        }

        private Quaternion Rotation(int offset)
        {
            float x = Float(offset);
            int yOffset = offset + sizeof(float);
            float y = Float(yOffset);
            int zOffset = offset + 2 * sizeof(float);
            float z = Float(zOffset);
            int wOffset = offset + 3 * sizeof(float);
            float w = Float(wOffset);

            return new Quaternion(
                x,
                y,
                z,
                w).Normalized();
        }
    }
}
