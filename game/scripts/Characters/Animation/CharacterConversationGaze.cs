using Godot;
using System.Text;

// Recovered from AA2Play.exe dee8451a1c7dab60703c0be9b0e01a82053f5e98dbcaf09f704cd440923d4517.
// Evidence: prototype/research/characters/gaze-semantics.md and matching full-static exports.
// This helper owns no scene processing: apply neck before propagating body/head, then eyes.
internal sealed class CharacterConversationGaze
{
    private const int RoutingSlotCount = 32;
    private const float ClosedEyeThreshold = 2;
    private const byte ClosedEyeSlot = 1;
    private const byte FirstAuthoredTarget = 3;
    private const byte LastAuthoredTarget = 12;
    private const int AuthoredTargetCount = 10;
    private const int LookTargetFileBytes = 844;
    private const int MatrixFloatCount = 16;
    private const int DescriptorHeaderBytes = 5;
    private const int DescriptorParameterWords = 12;
    private const float ExtendedDescriptorScale = 1.0099999904632568f;
    private const float EyeSeparation = 0.25f;
    private const float DampedGainScale = 0.004999999888241291f;
    private const float BoundedScaleHalf = 0.5f;
    private const float BoundedMaximumDistance = 50;
    private const float BoundedDistanceReciprocal = 0.02f;
    private const double MinimumAxisSquared = 0.0010000000474974513;
    private const float NarrowEyeScale = 0.800000011920929f;
    private const int MillisecondsPerSecond = 1000;
    private const int MaximumOpenness = 9;
    private const int OtherEyeFrame = 19;
    private const int OtherPelvisFrame = 26;
    private const float NoAngleCap = -1;
    private const float UnboundedYaw = -1;

    private enum TargetSource : byte
    {
        Camera = 0,
        OtherEyes = 1,
        OtherPelvis = 2
    }
    internal enum GazeAlgorithm
    {
        Unchanged = 0,
        Rest = 1,
        Bounded = 2,
        Damped = 3,
        Projected = 4,
        Averted = 5,
        Region = 6,
        ImmediateRegion = 7
    }

    internal readonly record struct EyePoses(Transform3D Right, Transform3D Left);
    private readonly record struct RegionResult(bool Inside, int Sign);
    private readonly record struct AxisResult(Basis Rotation, Vector3 Axis, float Angle);
    // 0x50CC00 loads two four-byte records per row from jg2_EyeNeck.lst.
    internal readonly record struct Routing(
        bool OverrideWhenClosed,
        byte Slot,
        byte NeckTarget,
        byte EyeTarget);
    internal sealed record RoutingTable(Routing[] HighDetail, Routing[] LowDetail)
    {
        internal Routing Resolve(int selection, bool highDetail, float eyeOpenness)
        {
            var rows = highDetail ? HighDetail : LowDetail;
            var route = selection >= 0 && selection < rows.Length ? rows[selection] : default;

            return route.OverrideWhenClosed && eyeOpenness < ClosedEyeThreshold ? route with
            {
                Slot = ClosedEyeSlot
            } : route;
        }
    }

    internal static RoutingTable ReadRouting(byte[] bytes)
    {
        var high = new Routing[RoutingSlotCount];
        var low = new Routing[RoutingSlotCount];
        string text = Encoding.ASCII.GetString(bytes);
        using var lines = new StringReader(text);
        int index = 0;
        while (lines.ReadLine() is { } line)
        {
            if (index == high.Length)
            {
                throw new InvalidDataException("Too many eye/neck routing rows.");
            }

            var cells = line.TrimEnd('\0').Split('\t');

            byte Value(int column)
            {
                return column < cells.Length && int.TryParse(cells[column], out int value)
                ? unchecked((byte)value) : (byte)0;
            }

            bool highOverride = Value(0) != 0;
            byte highSlot = Value(1);
            byte highNeck = Value(2);
            byte highEye = Value(3);
            high[index] = new Routing(
                highOverride,
                highSlot,
                highNeck,
                highEye);
            bool lowOverride = Value(4) != 0;
            byte lowSlot = Value(5);
            byte lowNeck = Value(6);
            byte lowEye = Value(7);
            low[index] = new Routing(
                lowOverride,
                lowSlot,
                lowNeck,
                lowEye);
            index++;
        }

        return new RoutingTable(high, low);
    }

    internal Routing SelectSelection(
        RoutingTable table,
        int selection,
        bool highDetail,
        float eyeOpenness)
    {
        var route = table.Resolve(selection, highDetail, eyeOpenness);
        SelectSlot(route.Slot);

        return route;
    }

    // 0x507940 / 0x507390. Target types 3..12 select the ten authored relative matrices.
    internal sealed record LookTargets(Transform3D Base, Transform3D[] Offsets)
    {
        internal Vector3 Resolve(byte targetType, Transform3D anchor)
        {
            if (targetType is < FirstAuthoredTarget or > LastAuthoredTarget)
            {
                throw new ArgumentOutOfRangeException(nameof(targetType));
            }

            return (anchor * Base * Offsets[targetType - FirstAuthoredTarget]).Origin;
        }
    }

    internal static LookTargets ReadLookTargets(byte[]? bytes)
    {
        if (bytes is null)
        {
            // 0x5074E0 is the native missing-file fallback, not a replacement for available DAT data.
            Vector3[] positions = [new(0,0,-2.5f),new(0,0,7),new(0,1,0),new(-1,1,0),new(-1,0,0),
                new(-1,-1,0),new(0,-1,0),new(1,-1,0),new(1,0,0),new(1,1,0)];

            var baseOrigin = new Vector3(0, -.3f, 3);
            global::Godot.Transform3D computedBase = new Transform3D(Basis.Identity, baseOrigin);
            global::Godot.Transform3D[] computedOffsets = positions.Select(
                value => new Transform3D(Basis.Identity, value)).ToArray();

            return new LookTargets(
                computedBase,
                computedOffsets);
        }
        if (bytes.Length != LookTargetFileBytes)
        {
            throw new InvalidDataException("Invalid gaze target DAT length.");
        }

        var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream);
        _ = reader.ReadInt32();

        Transform3D Matrix()
        {
            var m = new float[MatrixFloatCount];
            for (int i = 0; i < MatrixFloatCount; i++)
            {
                m[i] = reader.ReadSingle();
            }

            if (m.Any(
                value => !float.IsFinite(value)))
            {
                throw new InvalidDataException("Invalid gaze target DAT matrix.");
            }

            var x = new Vector3(m[0], m[1], m[2]);
            var y = new Vector3(m[4], m[5], m[6]);
            var z = new Vector3(m[8], m[9], m[10]);
            var origin = new Vector3(m[12], m[13], m[14]);

            return new Transform3D(
                x,
                y,
                z,
                origin);
        }
        var origin = Matrix();
        var offsets = Enumerable.Range(0, AuthoredTargetCount)
            .Select(
                _ => Matrix())
            .ToArray();

        return new LookTargets(origin, offsets);
    }

    // 0x50C780/0x50C940: target 0 uses supplied camera; 1/2 use another character's cached frame.
    internal static Vector3 ResolveTarget(
        byte targetType,
        Vector3 camera,
        LookTargets targets,
        Transform3D anchor,
        Func<int, Vector3?>? otherCharacterFrame = null)
    {
        return targetType switch
        {
            (byte)TargetSource.Camera => camera,
            (byte)TargetSource.OtherEyes => otherCharacterFrame?.Invoke(OtherEyeFrame) ?? camera, // AS00_N_megane
            (byte)TargetSource.OtherPelvis => otherCharacterFrame?.Invoke(OtherPelvisFrame) ?? camera, // a01_J_Kokan_010
            >= FirstAuthoredTarget and <= LastAuthoredTarget => targets.Resolve(targetType, anchor),
            _ => camera,
        };
    }

    internal sealed record Parameters(
        GazeAlgorithm Algorithm,
        float YawNegative,
        float YawPositive,
        float PitchNegative,
        float PitchPositive,
        uint Duration,
        uint Delay,
        float Gain,
        float Tolerance,
        float ExtraAngle,
        uint EnterDuration,
        uint EnterDelay,
        uint ReturnDuration,
        uint ReturnDelay,
        float ExtraNegative = 0,
        float ExtraPositive = 0)
    {
        internal static readonly Parameters Empty = new(
            GazeAlgorithm.Unchanged,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0);

        internal Parameters Mirror()
        {
            return this with
            {
                YawNegative = -YawPositive,
                YawPositive = -YawNegative
            };
        }
    }

    internal sealed record Descriptor(
        string[] Targets,
        IReadOnlyDictionary<int, Parameters> Slots,
        byte ExtendedMode,
        float Scale,
        float Convergence,
        byte Correction)
    {
        internal Parameters At(int slot)
        {
            return Slots.GetValueOrDefault(slot, Parameters.Empty);
        }
    }

    private readonly Descriptor _eyes;
    private readonly Descriptor _neck;
    private readonly Controller _neckState = new();
    private readonly Controller _right = new();
    private readonly Controller _left = new();
    private int _slot;
    private int _previousSlot;
    private bool _neckChanged;
    private bool _eyesChanged;
    private bool _eyesRegion;
    private bool _eyesAway;
    private readonly Clock _eyeClock = new();
    private bool _eyeTransition;
    private float _eyeDistance;
    private readonly MillisecondDelta _neckMilliseconds = new();
    private readonly MillisecondDelta _eyeMilliseconds = new();

    internal string RightEyeName
    {
        get
        {
            return _eyes.Targets[0];
        }
    }

    internal string LeftEyeName
    {
        get
        {
            return _eyes.Targets[1];
        }
    }

    internal string NeckName
    {
        get
        {
            return _neck.Targets[0];
        }
    }

    internal int Slot
    {
        get
        {
            return _slot;
        }
    }

    internal CharacterConversationGaze(Descriptor eyes, Descriptor neck)
    {
        if (eyes.Targets.Length != 2 || neck.Targets.Length != 1)
        {
            throw new ArgumentException("Eye and neck gaze descriptors have different target counts.");
        }

        _eyes = eyes;
        _neck = neck;
    }

    internal static Descriptor ReadEyes(byte[] bytes)
    {
        return Read(bytes, eyes: true);
    }

    internal static Descriptor ReadNeck(byte[] bytes)
    {
        return Read(bytes, eyes: false);
    }

    private static Descriptor Read(byte[] bytes, bool eyes)
    {
        var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream);
        if (reader.ReadBytes(DescriptorHeaderBytes) is not [1, 0, 0, 0, 0])
        {
            throw new InvalidDataException("Unsupported gaze descriptor header.");
        }

        byte extended = reader.ReadByte();
        if (extended > 1)
        {
            throw new InvalidDataException("Unsupported gaze descriptor mode.");
        }

        string Name()
        {
            int length = reader.ReadByte();
            var encoded = reader.ReadBytes(length);
            if (encoded.Length != length)
            {
                throw new EndOfStreamException();
            }

            for (int i = 0; i < encoded.Length; i++)
            {
                encoded[i] ^= byte.MaxValue;
            }

            // Frame names are ASCII. Display labels are Japanese and deliberately not used as keys.
            return Encoding.ASCII.GetString(encoded);
        }
        var names = eyes ? new[]
        {
            Name(),
            Name()
        } : new[]
        {
            Name()
        };
        var slots = new Dictionary<int, Parameters>();
        int count = reader.ReadUInt16();
        if (count > RoutingSlotCount)
        {
            throw new InvalidDataException("Too many gaze descriptor records.");
        }

        for (int i = 0; i < count; i++)
        {
            int slot = reader.ReadUInt16();
            _ = Name();
            var words = new uint[DescriptorParameterWords];
            for (int j = 0; j < words.Length; j++)
            {
                words[j] = reader.ReadUInt32();
            }

            float F(int word)
            {
                return BitConverter.UInt32BitsToSingle(words[word]);
            }

            float yawNegative = extended == 1 ? reader.ReadSingle() : -F(1);
            float pitchNegative = extended == 1 ? reader.ReadSingle() : -F(2);
            float extraNegative = eyes && extended == 1 ? reader.ReadSingle() : 0;
            float extraPositive = eyes && extended == 1 ? reader.ReadSingle() : 0;
            global::CharacterConversationGaze.GazeAlgorithm computedAlgorithm = (GazeAlgorithm)words[0];
            float computedYawNegative = yawNegative;
            float computedYawPositive = F(1);
            float computedPitchNegative = pitchNegative;
            float computedPitchPositive = F(2);
            uint computedDuration = words[3];
            uint computedDelay = words[4];
            float computedGain = F(5);
            float computedTolerance = F(6);
            float computedExtraAngle = F(7);
            var parameter = new Parameters(
                computedAlgorithm,
                computedYawNegative,
                computedYawPositive,
                computedPitchNegative,
                computedPitchPositive,
                computedDuration,
                computedDelay,
                computedGain,
                computedTolerance,
                computedExtraAngle,
                words[8],
                words[9],
                words[10],
                words[11],
                extraNegative,
                extraPositive);
            if (slot >= RoutingSlotCount || parameter.Algorithm is not (GazeAlgorithm.Unchanged or GazeAlgorithm.Rest or GazeAlgorithm.Bounded or GazeAlgorithm.Damped or GazeAlgorithm.Projected or GazeAlgorithm.Averted or GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion) || !slots.TryAdd(slot, parameter) ||
                new[]
                {
                    yawNegative,
                    F(1),
                    pitchNegative,
                    F(2),
                    F(5),
                    F(6),
                    F(7),
                    extraNegative,
                    extraPositive
                }
                    .Any(
                        value => !float.IsFinite(value)))
            {
                throw new InvalidDataException("Invalid gaze descriptor record.");
            }
        }
        byte correction = eyes && extended == 1 ? reader.ReadByte() : (byte)0;
        float convergence = eyes && extended == 1 ? reader.ReadSingle() : 0;
        if (!float.IsFinite(convergence) || reader.BaseStream.Position != reader.BaseStream.Length)
        {
            throw new InvalidDataException("Invalid gaze descriptor trailer.");
        }

        string[] computedTargets = names;
        global::System.Collections.Generic.IReadOnlyDictionary<int, global::CharacterConversationGaze.Parameters> computedSlots = slots;
        byte computedExtendedMode = extended;
        float computedScale = extended == 0 ? 1 : ExtendedDescriptorScale;

        return new Descriptor(
            computedTargets,
            computedSlots,
            computedExtendedMode,
            computedScale,
            convergence,
            correction);
    }

    internal void SelectSlot(int slot)
    {
        if (slot is < 0 or >= RoutingSlotCount || slot == _slot)
        {
            return;
        }

        _previousSlot = _slot;
        _slot = slot;
        _neckChanged = _eyesChanged = true;
    }

    internal Transform3D UpdateNeck(
        Transform3D authoredLocal,
        Transform3D parentGlobal,
        Vector3 targetModel,
        double delta)
    {
        uint dt = _neckMilliseconds.Advance(delta);
        var p = _neck.At(_slot);
        _neckState.Initialize(authoredLocal);
        if (_neckChanged)
        {
            _neckChanged = false;
            global::CharacterConversationGaze.Controller receiverNeckState = _neckState;
            global::CharacterConversationGaze.Parameters computedOld = _neck.At(_previousSlot);
            receiverNeckState.Select(
                computedOld,
                p,
                authoredLocal,
                parentGlobal,
                targetModel,
                0);
        }
        var result = _neckState.Update(
            p,
            authoredLocal,
            parentGlobal,
            targetModel,
            0,
            dt);
        // 0x5C9A30 restores the original local row lengths after orientation mutation.
        if (p.Algorithm != GazeAlgorithm.Unchanged || _neckState.Transition)
        {
            var unitBasis = UnitBasis(result.Basis);
            var scale = Lengths(authoredLocal.Basis);
            result.Basis = unitBasis * Basis.FromScale(scale);
        }

        result.Origin = authoredLocal.Origin;

        return result;
    }

    internal EyePoses UpdateEyes(
        Transform3D rightLocal,
        Transform3D rightParent,
        Transform3D leftLocal,
        Transform3D leftParent,
        Vector3 targetModel,
        double delta,
        float openness)
    {
        _right.Initialize(rightLocal);
        _left.Initialize(leftLocal);
        uint dt = _eyeMilliseconds.Advance(delta);
        var p = _eyes.At(_slot);
        var lp = p.Mirror();
        // 0x5CAE23..5CAFD5 transforms (.25,0,0,0) through the left parent.
        var separation = leftParent.Basis * new Vector3(EyeSeparation, 0, 0);
        var rightTarget = targetModel - separation;
        var leftTarget = targetModel + separation;
        var rightOrigin = (rightParent * rightLocal).Origin;
        var leftOrigin = (leftParent * leftLocal).Origin;
        _eyeDistance = rightOrigin.Lerp(leftOrigin, 0.5f).DistanceTo(rightTarget);
        float rc = -_eyes.Convergence, lc = _eyes.Convergence;
        if (_eyesChanged)
        {
            _eyesChanged = false;
            var previous = _eyes.At(_previousSlot);
            global::CharacterConversationGaze.Clock receiverEyeClock = _eyeClock;
            uint computedDuration2 = p.Algorithm == GazeAlgorithm.Damped ? 0 : previous.Duration;
            receiverEyeClock.Reset(computedDuration2, previous.Delay);
            _eyeTransition = _eyeClock.Active;
            _right.Previous = _right.Current;
            _left.Previous = _left.Current;
            _right.Damped = _right.Current;
            _left.Damped = _left.Current;
            _eyesAway = false;
            // Setup evaluates against the outgoing record before committing the new slot.
            bool eyesRegion = RegionAtOrigin(
                previous,
                rightLocal.Origin,
                rightParent,
                rightTarget,
                rc,
                true).Inside;
            if (!eyesRegion)
            {
                var mirroredPrevious = previous.Mirror();
                eyesRegion = RegionAtOrigin(
                    mirroredPrevious,
                    leftLocal.Origin,
                    leftParent,
                    leftTarget,
                    lc,
                    true).Inside;
            }
            _eyesRegion = eyesRegion;
            if (p.Algorithm == GazeAlgorithm.Averted)
            {
                global::Godot.Vector3 computedAxis4 = Vector3.Up;
                float computedAngle4 = _right.Side ? previous.YawNegative : previous.YawPositive;
                global::Godot.Basis computedBasis = new Basis(computedAxis4,
                    computedAngle4);
                var rightCandidate = new Transform3D(computedBasis, rightLocal.Origin);
                var leftPrevious = previous.Mirror();
                global::Godot.Vector3 computedAxis5 = Vector3.Up;
                float computedAngle5 = _left.Side ? leftPrevious.YawNegative : leftPrevious.YawPositive;
                global::Godot.Basis computedBasis2 = new Basis(computedAxis5,
                    computedAngle5);
                var leftCandidate = new Transform3D(computedBasis2, leftLocal.Origin);
                if (Region(
                    previous,
                    rightCandidate,
                    rightParent,
                    rightTarget,
                    rc,
                    false,
                    divideByDistance: true,
                    _eyeDistance).Inside ||
                    Region(
                        leftPrevious,
                        leftCandidate,
                        leftParent,
                        leftTarget,
                        lc,
                        false,
                        divideByDistance: true,
                        _eyeDistance).Inside)
                {
                    _right.Side = !_right.Side;
                    _left.Side = !_left.Side;
                }
            }
        }

        var r = _right.Current;
        var l = _left.Current;
        if (_eyeTransition)
        {
            // The native wrapper evaluates a copied controller with record gain temporarily zero.
            var rightParameters = p with
            {
                Gain = 0
            };
            var leftParameters = lp with
            {
                Gain = 0
            };
            (r, l) = EyeAlgorithm(
                rightParameters,
                leftParameters,
                rightLocal,
                rightParent,
                leftLocal,
                leftParent,
                rightTarget,
                leftTarget,
                rc,
                lc,
                dt,
                mutateState: false);
            r = CorrectOpenness(r, p, openness);
            l = CorrectOpenness(l, lp, openness);
            _right.Cached = r;
            _left.Cached = l;
            float weight = _eyeClock.Advance(dt);
            _eyeTransition = _eyeClock.Active;
            r = _right.Previous.InterpolateWith(r, weight);
            l = _left.Previous.InterpolateWith(l, weight);
            if (p.Algorithm is GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion)
            {
                bool copiedRegion = RegionAtOrigin(
                    p,
                    r.Origin,
                    rightParent,
                    rightTarget,
                    rc,
                    true).Inside ||
                    RegionAtOrigin(
                        lp,
                        l.Origin,
                        leftParent,
                        leftTarget,
                        lc,
                        true).Inside;
                if (copiedRegion != _eyesRegion)
                {
                    // 0x5CCFxx compares the copied region flag after blending, then dispatches live state.
                    _right.Current = r;
                    _left.Current = l;
                    (r, l) = EyeAlgorithm(
                        p,
                        lp,
                        r,
                        rightParent,
                        l,
                        leftParent,
                        rightTarget,
                        leftTarget,
                        rc,
                        lc,
                        dt,
                        mutateState: true);
                    r = CorrectOpenness(r, p, openness);
                    l = CorrectOpenness(l, lp, openness);
                }
            }
        }
        else
        {
            (r, l) = EyeAlgorithm(
                p,
                lp,
                rightLocal,
                rightParent,
                leftLocal,
                leftParent,
                rightTarget,
                leftTarget,
                rc,
                lc,
                dt,
                mutateState: true);
            r = CorrectOpenness(r, p, openness);
            l = CorrectOpenness(l, lp, openness);
        }
        r.Origin = rightLocal.Origin;
        l.Origin = leftLocal.Origin;
        _right.Current = r;
        _left.Current = l;

        return new EyePoses(r, l);
    }

    private EyePoses EyeAlgorithm(
        Parameters p,
        Parameters lp,
        Transform3D r,
        Transform3D rp,
        Transform3D l,
        Transform3D lparent,
        Vector3 rt,
        Vector3 lt,
        float rc,
        float lc,
        uint dt,
        bool mutateState)
    {
        if (p.Algorithm is not (GazeAlgorithm.Averted or GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion))
        {
            global::Godot.Transform3D computedRight = Instant(
                p,
                r,
                rp,
                rt,
                rc,
                dt,
                _right.Damped);
            global::Godot.Transform3D computedLeft = Instant(
                lp,
                l,
                lparent,
                lt,
                lc,
                dt,
                _left.Damped);
            var result = new EyePoses(computedRight,
                computedLeft);
            if (p.Algorithm == GazeAlgorithm.Damped && mutateState)
            {
                (_right.Damped, _left.Damped) = result;
                _right.Cached = Bounded(
                    p,
                    r,
                    rp,
                    rt,
                    rc);
                _left.Cached = Bounded(
                    lp,
                    l,
                    lparent,
                    lt,
                    lc);
            }

            return result;
        }
        bool region = RegionAtOrigin(
            p,
            r.Origin,
            rp,
            rt,
            rc,
            true).Inside ||
            RegionAtOrigin(
                lp,
                l.Origin,
                lparent,
                lt,
                lc,
                true).Inside;
        if (p.Algorithm == GazeAlgorithm.Averted)
        {
            if (!_eyesAway)
            {
                if (mutateState)
                {
                    // 0x5CD3D0 selects the nearer eye's projected region/side test.
                    bool leftNearer = lt.DistanceSquaredTo(lparent.Origin) < rt.DistanceSquaredTo(rp.Origin);
                    var check = leftNearer ? Region(
                        lp,
                        _left.Cached,
                        lparent,
                        lt,
                        lc,
                        true,
                        divideByDistance: true,
                        _eyeDistance)
                        : Region(
                            p,
                            _right.Cached,
                            rp,
                            rt,
                            rc,
                            true,
                            divideByDistance: true,
                            _eyeDistance);
                    bool side = leftNearer ? _left.Side : _right.Side;
                    if (check.Inside && check.Sign == (side ? -1 : 1))
                    {
                        _eyesAway = true;
                        BeginEyeTransition(p.EnterDuration, p.EnterDelay);
                    }
                }

                return new EyePoses(_right.Cached, _left.Cached);
            }
            // 0x5CD700 constructs one shared pitch from the right target, then applies each side's yaw.
            var v = new Transform3D(Basis.Identity, r.Origin).AffineInverse() * (rp.AffineInverse() * rt);
            float pitchY = -v.Y;
            var pitchVector = new Vector3(0, pitchY, v.Z);
            float pitchLimit = v.Y >= 0 ? p.PitchPositive : -p.PitchNegative;
            var pitch = Axis(pitchVector, Vector3.Back, pitchLimit).Rotation;

            float rightYaw = _right.Side ? p.YawNegative : p.YawPositive;
            global::Godot.Basis computedBasis6 = new Basis(Vector3.Up, rightYaw) * pitch;
            global::Godot.Transform3D computedRight2 = new Transform3D(computedBasis6, r.Origin);
            float leftYaw = _left.Side ? lp.YawNegative : lp.YawPositive;
            global::Godot.Basis computedBasis7 = new Basis(Vector3.Up, leftYaw) * pitch;
            global::Godot.Transform3D computedLeft2 = new Transform3D(computedBasis7, l.Origin);

            return new EyePoses(computedRight2,
                computedLeft2);
        }
        bool active = _eyesRegion;
        if (mutateState && region != active)
        {
            _eyesRegion = region;
            uint computedDuration3 = region ? p.Algorithm == GazeAlgorithm.ImmediateRegion ? 0 : p.EnterDuration : p.ReturnDuration;
            uint computedDelay2 = region ? p.EnterDelay : p.ReturnDelay;
            BeginEyeTransition(computedDuration3,
                computedDelay2);
        }
        if (!active)
        {
            var rightRest = new Transform3D(Basis.Identity, r.Origin);
            var leftRest = new Transform3D(Basis.Identity, l.Origin);

            return new EyePoses(rightRest, leftRest);
        }

        var algorithm = p.Algorithm == GazeAlgorithm.ImmediateRegion ? GazeAlgorithm.Damped : GazeAlgorithm.Bounded;
        var rightParameters = p with
        {
            Algorithm = algorithm
        };
        global::Godot.Transform3D computedRight3 = Instant(
            rightParameters,
            r,
            rp,
            rt,
            rc,
            dt,
            _right.Damped,
            wrap: false);
        var leftParameters = lp with
        {
            Algorithm = algorithm
        };
        global::Godot.Transform3D computedLeft3 = Instant(
            leftParameters,
            l,
            lparent,
            lt,
            lc,
            dt,
            _left.Damped,
            wrap: false);
        var tracked = new EyePoses(computedRight3,
            computedLeft3);
        if (algorithm == GazeAlgorithm.Damped && mutateState)
        {
            (_right.Damped, _left.Damped) = tracked;
            _right.Cached = Bounded(
                p,
                r,
                rp,
                rt,
                rc,
                wrap: false);
            _left.Cached = Bounded(
                lp,
                l,
                lparent,
                lt,
                lc,
                wrap: false);
        }

        return tracked;
    }

    private void BeginEyeTransition(uint duration, uint delay)
    {
        _right.Previous = _right.Current;
        _left.Previous = _left.Current;
        _right.Damped = _right.Current;
        _left.Damped = _left.Current;
        _eyeClock.Reset(duration, delay);
        _eyeTransition = _eyeClock.Active;
    }

    private sealed class Controller
    {
        internal Transform3D Current, Previous, Cached, Damped;
        internal bool Side;
        internal bool Transition
        {
            get
            {
                return _clock.Active;
            }
        }

        private bool _initialized;
        private bool _region;
        private bool _away;
        private readonly Clock _clock = new();

        internal void Initialize(Transform3D source)
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            Current = Previous = Cached = Damped = source;
        }

        internal void Select(
            Parameters old,
            Parameters next,
            Transform3D source,
            Transform3D parent,
            Vector3 target,
            float convergence)
        {
            Previous = Current;
            Damped = Current;
            global::CharacterConversationGaze.Clock receiverClock = _clock;
            uint computedDuration4 = next.Algorithm == GazeAlgorithm.Damped ? 0 : old.Duration;
            receiverClock.Reset(computedDuration4, old.Delay);
            _away = false;
            if (next.Algorithm == GazeAlgorithm.Averted)
            {
                global::Godot.Vector3 computedAxis6 = Vector3.Up;
                float computedAngle6 = Side ? old.YawNegative : old.YawPositive;
                global::Godot.Basis computedBasis3 = new Basis(computedAxis6, computedAngle6);
                var candidate = new Transform3D(computedBasis3, source.Origin);
                if (Region(
                    old,
                    candidate,
                    parent,
                    target,
                    convergence,
                    false,
                    divideByDistance: true).Inside)
                {
                    Side = !Side;
                }
            }
            _region = RegionAtOrigin(
                old,
                source.Origin,
                parent,
                target,
                convergence,
                true).Inside;
        }

        internal Transform3D Update(
            Parameters p,
            Transform3D source,
            Transform3D parent,
            Vector3 target,
            float convergence,
            uint dt)
        {
            bool transition = _clock.Active;
            global::CharacterConversationGaze.Parameters computedP = transition ? p with
            {
                Gain = 0
            } : p;
            global::Godot.Transform3D computedSource = source;
            global::Godot.Transform3D computedParent = parent;
            global::Godot.Vector3 computedTarget = target;
            float computedConvergence = convergence;
            uint computedDt = dt;
            bool computedMutate = !transition;
            var result = Evaluate(
                computedP,
                computedSource,
                computedParent,
                computedTarget,
                computedConvergence,
                computedDt,
                computedMutate);
            if (transition)
            {
                Cached = result;
                var previous = Previous;
                float weight = _clock.Advance(dt);
                result = previous.InterpolateWith(result, weight);
                // The single transition wrapper shares byte +0x38 with mode-5's state.
                if (p.Algorithm == GazeAlgorithm.Averted)
                {
                    _away = _clock.Active;
                }
                // 0x5CC389..5CC39B: the copy may cross a region during a fade.
                // Re-dispatch live state immediately, using the just blended working local.
                if (p.Algorithm is GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion && RegionAtOrigin(
                    p,
                    result.Origin,
                    parent,
                    target,
                    convergence,
                    true).Inside != _region)
                {
                    Current = result;
                    result = Evaluate(
                        p,
                        result,
                        parent,
                        target,
                        convergence,
                        dt,
                        mutate: true);
                }
            }
            Current = result;

            return result;
        }

        private Transform3D Evaluate(
            Parameters p,
            Transform3D source,
            Transform3D parent,
            Vector3 target,
            float convergence,
            uint dt,
            bool mutate)
        {
            if (p.Algorithm is not (GazeAlgorithm.Averted or GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion))
            {
                var result = Instant(
                    p,
                    source,
                    parent,
                    target,
                    convergence,
                    dt,
                    Damped);
                if (p.Algorithm == GazeAlgorithm.Damped && mutate)
                {
                    Damped = result;
                    Cached = Bounded(
                        p,
                        source,
                        parent,
                        target,
                        convergence);
                }

                return result;
            }
            global::CharacterConversationGaze.Parameters computedP2 = p;
            global::Godot.Transform3D computedSource2 = p.Algorithm == GazeAlgorithm.Averted ? Cached : new Transform3D(Basis.Identity, source.Origin);
            global::Godot.Transform3D computedParent2 = parent;
            global::Godot.Vector3 computedTarget2 = target;
            float computedConvergence2 = convergence;
            bool computedUnboundedYaw = p.Algorithm != GazeAlgorithm.Averted;
            bool computedDivideByDistance = p.Algorithm == GazeAlgorithm.Averted;
            var region = Region(
                computedP2,
                computedSource2,
                computedParent2,
                computedTarget2,
                computedConvergence2,
                computedUnboundedYaw,
                divideByDistance: computedDivideByDistance);
            if (p.Algorithm == GazeAlgorithm.Averted)
            {
                if (!_away)
                {
                    if (region.Inside && mutate)
                    {
                        _away = true;
                        Previous = Damped = Current;
                        _clock.Reset(p.EnterDuration, p.EnterDelay);
                    }

                    return Cached;
                }

                // 0x5CC5D0 delegates to projected rotation, with no explicit vector.
                return Projected(
                    p,
                    source,
                    parent,
                    target);
            }
            bool active = _region;
            if (region.Inside != active && mutate)
            {
                _region = region.Inside;
                Previous = Damped = Current;
                global::CharacterConversationGaze.Clock receiverClock2 = _clock;
                uint computedDuration5 = region.Inside ? p.Algorithm == GazeAlgorithm.ImmediateRegion ? 0 : p.EnterDuration : p.ReturnDuration;
                uint computedDelay3 = region.Inside ? p.EnterDelay : p.ReturnDelay;
                receiverClock2.Reset(computedDuration5,
                    computedDelay3);
            }
            if (!active)
            {
                return source;
            }

            var trackedParameters = p with
            {
                Algorithm = p.Algorithm == GazeAlgorithm.ImmediateRegion ? GazeAlgorithm.Damped : GazeAlgorithm.Bounded
            };
            var tracked = Instant(
                trackedParameters,
                source,
                parent,
                target,
                convergence,
                dt,
                Damped,
                wrap: false);
            if (p.Algorithm == GazeAlgorithm.ImmediateRegion && mutate)
            {
                Damped = tracked;
                Cached = Bounded(
                    p,
                    source,
                    parent,
                    target,
                    convergence,
                    wrap: false);
            }

            return tracked;
        }
    }

    private static Transform3D Instant(
        Parameters p,
        Transform3D source,
        Transform3D parent,
        Vector3 target,
        float convergence,
        uint dt,
        Transform3D previous,
        bool wrap = true)
    {
        switch (p.Algorithm)
        {
            case GazeAlgorithm.Unchanged:
                return source;
            case GazeAlgorithm.Rest:
                return new Transform3D(Basis.Identity, source.Origin);
            case GazeAlgorithm.Bounded:
                return Bounded(
                    p,
                    source,
                    parent,
                    target,
                    convergence,
                    wrap);
            case GazeAlgorithm.Damped:
                return Damped(
                    p,
                    source,
                    parent,
                    target,
                    convergence,
                    dt,
                    previous,
                    wrap);
            case GazeAlgorithm.Projected:
                return Projected(
                    p,
                    source,
                    parent,
                    target);
            case GazeAlgorithm.Averted:
            case GazeAlgorithm.Region:
            case GazeAlgorithm.ImmediateRegion:
            default:
                throw new InvalidOperationException("Stateful gaze algorithm requires its controller.");
        }
    }

    private static Transform3D Damped(
        Parameters p,
        Transform3D source,
        Transform3D parent,
        Vector3 target,
        float convergence,
        uint dt,
        Transform3D previous,
        bool wrap)
    {
        var bounded = Bounded(
            p,
            source,
            parent,
            target,
            convergence,
            wrap);
        float gain = dt * p.Gain * DampedGainScale;
        float weight = Math.Min(1, gain);

        return previous.InterpolateWith(bounded, weight);
    }

    // Native +Z forward; transposition reverses P*Y into Godot Y*P.
    internal static Transform3D Bounded(
        Parameters p,
        Transform3D source,
        Transform3D parent,
        Vector3 target,
        float convergence = 0,
        bool wrap = true)
    {
        var world = parent * new Transform3D(Basis.Identity, source.Origin);
        var v = world.AffineInverse() * target;
        float distance = v.Length();
        if (distance != 0)
        {
            v.X += convergence / Math.Max(distance, 1);
        }

        float scale = BoundedScaleHalf + BoundedScaleHalf * Mathf.Clamp(distance, 0, BoundedMaximumDistance) * BoundedDistanceReciprocal;
        var yawVector = new Vector3(v.X, 0, v.Z);
        var yaw = Axis(yawVector, Vector3.Back, NoAngleCap);
        float bound = yaw.Axis.Y > 0 ? p.YawPositive * scale : -p.YawNegative * scale;
        float angle = ClampYaw(
            yaw.Angle,
            bound,
            wrap,
            strictPositive: false);
        Basis pitch = Basis.Identity;
        if (p.PitchNegative != 0 || p.PitchPositive != 0)
        {
            var u = (world * new Transform3D(yaw.Rotation, Vector3.Zero)).AffineInverse() * target;
            var pitchVector = new Vector3(0, u.Y, u.Z);
            float pitchLimit = u.Y < 0 ? p.PitchPositive : -p.PitchNegative;
            pitch = Axis(pitchVector, Vector3.Back, pitchLimit).Rotation;
        }
        Basis y;
        if (yaw.Axis.LengthSquared() > MinimumAxisSquared)
        {
            y = new Basis(yaw.Axis, angle);
        }
        else
        {
            var sourceScale = Lengths(source.Basis);
            y = Basis.FromScale(sourceScale);
        }

        global::Godot.Basis computedBasis4 = y * pitch;

        return new Transform3D(computedBasis4, source.Origin);
    }

    internal static Transform3D Projected(
        Parameters p,
        Transform3D source,
        Transform3D parent,
        Vector3 target)
    {
        var world = parent * new Transform3D(Basis.Identity, source.Origin);
        var v = world.AffineInverse() * target;
        float computedX4 = -v.X;
        global::Godot.Vector3 computedA = new Vector3(computedX4, 0, v.Z);
        var yaw = Axis(computedA, Vector3.Back, NoAngleCap);
        float bound = v.X < 0 ? p.YawPositive : -p.YawNegative;
        float angle = ClampYaw(
            yaw.Angle,
            bound,
            true,
            strictPositive: true);
        Basis pitch = Basis.Identity;
        if (p.PitchNegative != 0 || p.PitchPositive != 0)
        {
            var yawVector = new Vector3(v.X, 0, v.Z);
            var unflipped = Axis(yawVector, Vector3.Back, NoAngleCap);
            var u = (world * new Transform3D(unflipped.Rotation, Vector3.Zero)).AffineInverse() * target;
            float pitchY = -u.Y;
            var pitchVector = new Vector3(0, pitchY, u.Z);
            float pitchLimit = u.Y >= 0 ? p.PitchPositive : -p.PitchNegative;
            pitch = Axis(pitchVector, Vector3.Back, pitchLimit).Rotation;
        }
        Basis y;
        if (yaw.Axis.LengthSquared() > MinimumAxisSquared)
        {
            y = new Basis(yaw.Axis, angle);
        }
        else
        {
            var sourceScale = Lengths(source.Basis);
            y = Basis.FromScale(sourceScale);
        }

        global::Godot.Basis computedBasis5 = y * pitch;

        return new Transform3D(computedBasis5, source.Origin);
    }

    private static float ClampYaw(
        float angle,
        float bound,
        bool wrap,
        bool strictPositive)
    {
        if ((strictPositive ? bound > 0 : bound >= 0) && angle >= bound)
        {
            return wrap && angle > Mathf.Pi - bound ? Mathf.Pi - angle : bound;
        }

        return angle;
    }

    private static RegionResult Region(
        Parameters p,
        Transform3D source,
        Transform3D parent,
        Vector3 target,
        float convergence,
        bool unboundedYaw,
        bool divideByDistance = false,
        float? measuredDistance = null)
    {
        // 0x5CEFB0..5CF023: the byte indexes {positiveYaw,-1} and {negativeYaw,-1}.
        // It is a bound selector, NOT the rear-wrap option. Region tests select index 1
        // for an uncapped yaw target; index 0 negates the stored negative input.
        var regionParameters = unboundedYaw ? p with
        {
            YawPositive = UnboundedYaw,
            YawNegative = 1
        }
            : p with
            {
                YawNegative = -p.YawNegative
            };
        var bounded = Bounded(
            regionParameters,
            source,
            parent,
            target,
            convergence,
            wrap: false);
        var a = new Vector3(bounded.Basis.Z.X, 0, bounded.Basis.Z.Z);
        var b = new Vector3(source.Basis.Z.X, 0, source.Basis.Z.Z);
        float angle = AngleBetween(a, b);
        float distance = measuredDistance ?? (parent * source).Origin.DistanceTo(target);
        float tolerance = divideByDistance && distance != 0 ? p.Tolerance / distance : p.Tolerance;

        bool inside = angle <= tolerance;
        float computedValue = a.X * b.Z - a.Z * b.X;
        int sign = Math.Sign(computedValue);

        return new RegionResult(inside, sign);
    }

    private static RegionResult RegionAtOrigin(
        Parameters p,
        Vector3 origin,
        Transform3D parent,
        Vector3 target,
        float convergence,
        bool unboundedYaw)
    {
        var source = new Transform3D(Basis.Identity, origin);

        return Region(
            p,
            source,
            parent,
            target,
            convergence,
            unboundedYaw);
    }

    internal static Transform3D CorrectOpenness(Transform3D matrix, Parameters p, float openness)
    {
        var forward = matrix.Basis.Z;
        float length = forward.Length();
        float yaw = 0;
        float pitch = 0;
        if (length != 0)
        {
            float normalizedX = forward.X / length;
            float normalizedZ = forward.Z / length;
            yaw = MathF.Atan2(normalizedX, normalizedZ);
            float normalizedY = forward.Y / length;
            float boundedY = Mathf.Clamp(normalizedY, -1, 1);
            pitch = -MathF.Asin(boundedY);
        }
        float e = openness * (1f / MaximumOpenness);
        float computedVal1 = p.PitchNegative;
        float computedVal12 = p.PitchPositive;
        float computedVal22 = p.PitchPositive - (p.PitchPositive - p.PitchNegative) * e * e;
        float computedVal2 = Math.Min(computedVal12,
            computedVal22);
        float lower = Math.Max(computedVal1, computedVal2);
        float upper = Math.Max(p.PitchNegative, p.PitchPositive);
        float computedVal13 = lower;
        float computedVal23 = Math.Min(upper, pitch);
        pitch = Math.Max(computedVal13, computedVal23);
        var rotation = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch);
        var scale = Lengths(matrix.Basis);
        matrix.Basis = rotation * Basis.FromScale(scale);

        return matrix;
    }

    private static AxisResult Axis(Vector3 a, Vector3 b, float cap)
    {
        float angle = AngleBetween(a, b);
        if (cap > 0 && angle > cap)
        {
            angle = cap;
        }

        var axis = b.Cross(a).Normalized();

        var rotation = axis == Vector3.Zero ? Basis.Identity : new Basis(axis, angle);

        return new AxisResult(rotation, axis, angle);
    }

    private static float AngleBetween(Vector3 a, Vector3 b)
    {
        float product = a.Length() * b.Length();
        if (product == 0)
        {
            return 0;
        }
        float normalizedDot = a.Dot(b) / product;
        float boundedDot = Mathf.Clamp(normalizedDot, -1, 1);

        return MathF.Acos(boundedDot);
    }

    private static Vector3 Lengths(Basis basis)
    {
        float computedX = basis.X.Length();
        float computedY = basis.Y.Length();
        float computedZ = basis.Z.Length();

        return new(computedX, computedY, computedZ);
    }

    private static Basis UnitBasis(Basis basis)
    {
        global::Godot.Vector3 computedColumn0 = basis.X.Normalized();
        global::Godot.Vector3 computedColumn1 = basis.Y.Normalized();
        global::Godot.Vector3 computedColumn2 = basis.Z.Normalized();

        return new(computedColumn0, computedColumn1, computedColumn2);
    }

    // 0x50DA30: transpose native S*rest into Godot rest*S, preserving rest translation.
    internal static Transform3D EyeExpressionScale(Transform3D rest, int selector)
    {
        float factor = selector == 0 ? 1 : NarrowEyeScale;
        var scale = new Vector3(factor, 1, factor);
        var basis = Basis.FromScale(scale);
        var extra = new Transform3D(basis, Vector3.Zero);

        return rest * extra;
    }

    internal static uint Milliseconds(double delta)
    {
        if (!double.IsFinite(delta) || delta <= 0)
        {
            return 0;
        }
        double elapsed = delta * MillisecondsPerSecond;

        return (uint)Math.Min(elapsed, uint.MaxValue);
    }

    // Godot exposes seconds while the native owner supplies wall-clock integer milliseconds.
    // Carry the sub-millisecond remainder so 60 fixed ticks represent 1000ms, not 960ms.
    internal sealed class MillisecondDelta
    {
        private double _fraction;

        internal uint Advance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds <= 0)
            {
                return 0;
            }

            double elapsed = seconds * MillisecondsPerSecond + _fraction;
            uint milliseconds = (uint)Math.Min(elapsed, uint.MaxValue);
            _fraction = elapsed >= uint.MaxValue ? 0 : elapsed - milliseconds;

            return milliseconds;
        }
    }

    // 0x5CF1E0: unsigned clocks, delay overshoot discarded, ratio sampled before increment.
    internal sealed class Clock
    {
        internal uint Duration, Delay, Elapsed, DelayElapsed;
        internal bool Active;

        internal void Reset(uint duration, uint delay)
        {
            Duration = duration;
            Delay = delay;
            Elapsed = DelayElapsed = 0;
            Active = duration != 0 || delay != 0;
        }

        internal float Advance(uint dt)
        {
            if (DelayElapsed < Delay)
            {
                DelayElapsed = unchecked(DelayElapsed + dt);
                Active = true;

                return 0;
            }
            float ratio = Duration == 0 ? 1 : Elapsed / (float)Duration;
            Elapsed = unchecked(Elapsed + dt);
            Active = ratio < 1;

            return Active ? (2 - ratio) * ratio : 1;
        }
    }
}

// 0x50C0E0/0x50C330. Apply as a mode-2 extra matrix: local = authored * extra.
internal sealed class NativeEyeHighlight
{
    private const uint InitialClock = 25;
    private const uint Duration = 50;
    private const float ProgressRate = 0.019999999552965164f;
    private uint _clock = InitialClock;
    private bool _phase;
    private readonly CharacterConversationGaze.MillisecondDelta _milliseconds = new();

    internal void Restart()
    {
        _clock = InitialClock;
    }

    internal float Update(double delta)
    {
        uint elapsed = unchecked(_clock + _milliseconds.Advance(delta));
        _clock = Math.Min(Duration, elapsed);
        float u = _clock * ProgressRate;
        const float amplitude = 0.008999999612569809f;
        float a = _phase ? amplitude : -amplitude, b = -a;
        float value = a + (b - a) * (3 - 2 * u) * u * u;
        if (_clock == Duration)
        {
            _clock = 0;
            _phase = !_phase;
        }

        return value;
    }
}
