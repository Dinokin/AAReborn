using System.Buffers.Binary;
using Godot;

internal partial class CharacterConversationAnimation : Node
{
    private Timeline _timeline = null!;
    private Node3D _model = null!;
    private Skeleton3D _rig = null!;
    private Node3D[] _attachments = [];
    private Transform3D _initialNeckInverse;
    private Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>> _mapFrames = null!;
    private Func<int, bool>? _isDynamicBone;
    private Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>, double, bool>? _constraints;
    private Action<Action>? _rebuildPhysics;
    private int _appliedClip;
    private readonly Dictionary<string, Transform3D> _locals = new(StringComparer.Ordinal);
    // Conversation setup 0x4498D4..0x44992E draws period and initial clock
    // independently as rand()%2001+3000; the native CRT rand returns 15 bits.
    private readonly int _breathingPeriodMilliseconds = 3000 + CampusRandom.Shared.Draw() % 2001;
    private double _breathingClockMilliseconds = 3000 + CampusRandom.Shared.Draw() % 2001;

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
        Action<Action>? rebuildPhysics = null)
    {
        var animation = new CharacterConversationAnimation
        {
            Name = "ConversationAnimation",
            // Authored motion drives fixed BPS anchors before BPS (0) and TTY (10).
            ProcessPhysicsPriority = -20,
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
        };
        model.AddChild(animation);

        return animation;
    }

    internal void SelectClip(int clip)
    {
        if (_timeline.SelectClip(clip))
        {
            _model.SetMeta("preview_clip", clip);
        }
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
            if ((!resetPoses && _isDynamicBone?.Invoke(bone) == true) || !frames.TryGetValue(_rig.GetBoneName(bone), out var target))
            {
                continue;
            }

            int parent = _rig.GetBoneParent(bone);
            if (parent >= 0)
            {
                if (!frames.TryGetValue(_rig.GetBoneName(parent), out var parentPose))
                {
                    parentPose = _rig.GetBoneGlobalPose(parent);
                }

                target = parentPose.AffineInverse() * target;
            }
            _rig.SetBonePose(bone, target);
        }
        if (frames.TryGetValue("a01_J_Neck_03", out var neck))
        {
            CharacterModel.MoveHead(_attachments, neck * _initialNeckInverse, resetPoses);
        }
    }

    private Dictionary<string, Transform3D> ApplyBreathing(double delta, Dictionary<string, Transform3D> frames)
    {
        // 0x44A710 disables its mode-2 extra matrix for these native body clips.
        int clip = _timeline.CurrentClip;
        if (clip is >= 1 and <= 42 or 44 || !frames.TryGetValue("Null_kao", out var reference))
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
            _breathingClockMilliseconds = (_breathingClockMilliseconds + delta * 1000) % _breathingPeriodMilliseconds;
        }

        float distance = camera.GlobalPosition.DistanceTo(_model.ToGlobal(reference.Origin));
        float offset = BreathingOffset(
            clip,
            _breathingClockMilliseconds,
            _breathingPeriodMilliseconds,
            distance);
        var spine = _locals.GetValueOrDefault("a01_J_Spin_020", _rig.GetBoneRest(bone));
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
        float distance)
    {
        if (clip is >= 1 and <= 42 or 44 || periodMilliseconds <= 0)
        {
            return 0;
        }
        // Literal binary32 constants at 0x73650C, 0x736848, 0x736410 and 0x7364A8.
        float amplitude = 0.03f * Mathf.Clamp((distance - 5) * (1f / 15), 0, 1);
        float phase = (float)(clockMilliseconds / periodMilliseconds) * 360f * 0.01745329238474369f;

        return amplitude * Mathf.Cos(phase);
    }

    // XA uses a duration in seconds, not a fixed frames-per-second assumption.
    // Layout and equations: research/characters/animation-semantics.md, 0x6010F0/0x6012C0.
    internal sealed class Timeline
    {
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
            byte Easing)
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
            int Mode);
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
                int offset = 10 + index * CharacterPose.ClipSize;
                float duration = Float(offset + 0x40), start = Float(offset + 0x48), end = Float(offset + 0x4c);
                if (!float.IsFinite(duration) || !float.IsFinite(start) || !float.IsFinite(end) || duration < 0 || start < 0 || end < start)
                {
                    throw new InvalidDataException("Invalid conversation XA clip range or duration.");
                }

                _clips[index] = new Clip(
                    duration,
                    start,
                    end,
                    bytes[offset + 0x50] == 1,
                    bytes[offset + 0x51],
                    bytes[offset + 0x52] == 1,
                    Int(offset + 0x53),
                    bytes[offset + 0x57] == 1,
                    BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 0x58, 4)),
                    bytes[offset + 0x5c]);
            }

            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream);
            stream.Position = 10 + CharacterPose.ClipCount * CharacterPose.ClipSize;
            int count = reader.ReadInt32();
            if (count is < 0 or > 8192)
            {
                throw new InvalidDataException("Invalid conversation XA track count.");
            }

            var tracks = new List<Track>(count);
            for (int index = 0; index < count; index++)
            {
                var (name, keys, mode) = CharacterPose.ReadTrackHeader(reader);
                if (keys > 0)
                {
                    tracks.Add(new Track(
                        name,
                        (int)stream.Position,
                        keys,
                        mode));
                }

                stream.Position += keys * (long)CharacterPose.KeySize;
            }
            _tracks = tracks.ToArray();
            _current = new State(initialClip, _clips[initialClip].InitialFrame);
        }

        internal bool SelectClip(int clip)
        {
            if (!CharacterPose.IsClipIndex(clip) || _queued?.Clip == clip || _queued is null && _current.Clip == clip)
            {
                return false;
            }

            var next = new State(clip, _clips[clip].InitialFrame);
            if (_clips[_current.Clip].FadeMilliseconds == 0)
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
                _fadeElapsed += seconds * 1000;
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
                    state.Frame += clip.Reverse
                        ? MathF.Ceiling((clip.Start - state.Frame) / width) * width
                        : -MathF.Ceiling((state.Frame - clip.End) / width) * width;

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
                weight = Mathf.Clamp((float)(_fadeElapsed / _clips[_current.Clip].FadeMilliseconds), 0, 1);
                weight = _clips[_current.Clip].Easing switch
                {
                    1 => weight * weight,
                    2 => (2 - weight) * weight,
                    3 => (1 - Mathf.Cos(Mathf.Pi * weight)) * 0.5f,
                    _ => weight,
                };
            }
            foreach (var track in _tracks)
            {
                var pose = Evaluate(track, _current.Frame);
                if (_queued is { } incoming)
                {
                    pose = pose.InterpolateWith(Evaluate(track, incoming.Frame), weight);
                }

                output[track.Name] = pose;
            }
        }

        private Transform3D Evaluate(Track track, float frame)
        {
            int lower, upper;
            if (track.Count == 1)
            {
                lower = upper = 0;
            }
            else if (Index(track, track.Count - 1) < track.Count)
            {
                lower = Math.Clamp((int)frame, 0, track.Count - 1);
                upper = Math.Clamp((int)frame + 1, 0, track.Count - 1);
            }
            else
            {
                // Native sparse-key selection deliberately extrapolates outside the range.
                lower = Lower(track, (int)frame);
                upper = Upper(track, (int)frame + 1);
            }
            int a = track.Offset + lower * CharacterPose.KeySize;
            int b = track.Offset + upper * CharacterPose.KeySize;
            int start = Int(a), end = Int(b);
            float blend = start == end ? 0 : (frame - start) / (end - start);
            if (track.Mode == 1)
            {
                var first = new Transform3D(new Basis(Vector(a + 4), Vector(a + 16), Vector(a + 28)), Vector3.Zero);
                var last = new Transform3D(new Basis(Vector(b + 4), Vector(b + 16), Vector(b + 28)), Vector3.Zero);

                return first.InterpolateWith(last, blend);
            }
            if (track.Mode == 2)
            {
                var translation = Vector(a + 4).Lerp(Vector(b + 4), blend);
                var euler = Vector(a + 16).Lerp(Vector(b + 16), blend);
                var scale = Vector(a + 28).Lerp(Vector(b + 28), blend);
                var pivot = Vector(a + 40).Lerp(Vector(b + 40), blend);
                var basis = new Basis(Vector3.Back, euler.Z) * new Basis(Vector3.Up, euler.Y) *
                    new Basis(Vector3.Right, euler.X) * Basis.FromScale(scale);

                return new Transform3D(basis, translation + pivot - basis * pivot);
            }
            var rotation = Rotation(a + 4).Slerp(Rotation(b + 4), blend).Normalized();

            return new Transform3D(new Basis(rotation) * Basis.FromScale(Vector(a + 40).Lerp(Vector(b + 40), blend)),
                Vector(a + 28).Lerp(Vector(b + 28), blend));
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
            return Int(track.Offset + index * CharacterPose.KeySize);
        }

        private int Int(int offset)
        {
            return BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(offset, 4));
        }

        private float Float(int offset)
        {
            return BinaryPrimitives.ReadSingleLittleEndian(_bytes.AsSpan(offset, 4));
        }

        private Vector3 Vector(int offset)
        {
            return new(Float(offset), Float(offset + 4), Float(offset + 8));
        }

        private Quaternion Rotation(int offset)
        {
            return new Quaternion(
                Float(offset),
                Float(offset + 4),
                Float(offset + 8),
                Float(offset + 12)).Normalized();
        }
    }
}
