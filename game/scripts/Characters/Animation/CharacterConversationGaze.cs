using Godot;
using System.Text;

// Recovered from AA2Play.exe dee8451a1c7dab60703c0be9b0e01a82053f5e98dbcaf09f704cd440923d4517.
// Evidence: prototype/research/characters/gaze-semantics.md and matching full-static exports.
// This helper owns no scene processing: apply neck before propagating body/head, then eyes.
internal sealed class CharacterConversationGaze
{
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

            return route.OverrideWhenClosed && eyeOpenness < 2 ? route with
            {
                Slot = 1
            } : route;
        }
    }

    internal static RoutingTable ReadRouting(byte[] bytes)
    {
        var high = new Routing[32];
        var low = new Routing[32];
        using var lines = new StringReader(Encoding.ASCII.GetString(bytes));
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

            high[index] = new Routing(
                Value(0) != 0,
                Value(1),
                Value(2),
                Value(3));
            low[index] = new Routing(
                Value(4) != 0,
                Value(5),
                Value(6),
                Value(7));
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
            if (targetType is < 3 or > 12)
            {
                throw new ArgumentOutOfRangeException(nameof(targetType));
            }

            return (anchor * Base * Offsets[targetType - 3]).Origin;
        }
    }

    internal static LookTargets ReadLookTargets(byte[]? bytes)
    {
        if (bytes is null)
        {
            // 0x5074E0 is the native missing-file fallback, not a replacement for available DAT data.
            Vector3[] positions = [new(0,0,-2.5f),new(0,0,7),new(0,1,0),new(-1,1,0),new(-1,0,0),
                new(-1,-1,0),new(0,-1,0),new(1,-1,0),new(1,0,0),new(1,1,0)];

            return new LookTargets(
                new Transform3D(Basis.Identity, new Vector3(0, -.3f, 3)),
                positions.Select(
                    value => new Transform3D(Basis.Identity, value)).ToArray());
        }
        if (bytes.Length != 844)
        {
            throw new InvalidDataException("Invalid gaze target DAT length.");
        }

        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
        _ = reader.ReadInt32();

        Transform3D Matrix()
        {
            var m = new float[16];
            for (int i = 0; i < 16; i++)
            {
                m[i] = reader.ReadSingle();
            }

            if (m.Any(
                value => !float.IsFinite(value)))
            {
                throw new InvalidDataException("Invalid gaze target DAT matrix.");
            }

            return new Transform3D(
                new Vector3(m[0], m[1], m[2]),
                new Vector3(m[4], m[5], m[6]),
                new Vector3(m[8], m[9], m[10]),
                new Vector3(m[12], m[13], m[14]));
        }
        var origin = Matrix();
        var offsets = Enumerable.Range(0, 10)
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
            1 => otherCharacterFrame?.Invoke(19) ?? camera, // AS00_N_megane
            2 => otherCharacterFrame?.Invoke(26) ?? camera, // a01_J_Kokan_010
            >= 3 and <= 12 => targets.Resolve(targetType, anchor),
            _ => camera,
        };
    }

    internal sealed record Parameters(
        int Algorithm,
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
        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
        if (reader.ReadBytes(5) is not [1, 0, 0, 0, 0])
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
                encoded[i] ^= 0xff;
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
        if (count > 32)
        {
            throw new InvalidDataException("Too many gaze descriptor records.");
        }

        for (int i = 0; i < count; i++)
        {
            int slot = reader.ReadUInt16();
            _ = Name();
            var words = new uint[12];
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
            var parameter = new Parameters(
                (int)words[0],
                yawNegative,
                F(1),
                pitchNegative,
                F(2),
                words[3],
                words[4],
                F(5),
                F(6),
                F(7),
                words[8],
                words[9],
                words[10],
                words[11],
                extraNegative,
                extraPositive);
            if (slot >= 32 || parameter.Algorithm is < 0 or > 7 || !slots.TryAdd(slot, parameter) ||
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

        return new Descriptor(
            names,
            slots,
            extended,
            extended == 0 ? 1 : 1.0099999904632568f,
            convergence,
            correction);
    }

    internal void SelectSlot(int slot)
    {
        if (slot is < 0 or > 31 || slot == _slot)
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
            _neckState.Select(
                _neck.At(_previousSlot),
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
        if (p.Algorithm != 0 || _neckState.Transition)
        {
            result.Basis = UnitBasis(result.Basis) * Basis.FromScale(Lengths(authoredLocal.Basis));
        }

        result.Origin = authoredLocal.Origin;

        return result;
    }

    internal (Transform3D Right, Transform3D Left) UpdateEyes(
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
        var separation = leftParent.Basis * new Vector3(0.25f, 0, 0);
        var rightTarget = targetModel - separation;
        var leftTarget = targetModel + separation;
        _eyeDistance = ((rightParent * rightLocal).Origin.Lerp((leftParent * leftLocal).Origin, 0.5f)).DistanceTo(rightTarget);
        float rc = -_eyes.Convergence, lc = _eyes.Convergence;
        if (_eyesChanged)
        {
            _eyesChanged = false;
            var previous = _eyes.At(_previousSlot);
            _eyeClock.Reset(p.Algorithm == 3 ? 0 : previous.Duration, previous.Delay);
            _eyeTransition = _eyeClock.Active;
            _right.Previous = _right.Current;
            _left.Previous = _left.Current;
            _right.Damped = _right.Current;
            _left.Damped = _left.Current;
            _eyesAway = false;
            // Setup evaluates against the outgoing record before committing the new slot.
            _eyesRegion = Region(
                previous,
                new Transform3D(Basis.Identity, rightLocal.Origin),
                rightParent,
                rightTarget,
                rc,
                true).Inside ||
                Region(
                    previous.Mirror(),
                    new Transform3D(Basis.Identity, leftLocal.Origin),
                    leftParent,
                    leftTarget,
                    lc,
                    true).Inside;
            if (p.Algorithm == 5)
            {
                var rightCandidate = new Transform3D(new Basis(Vector3.Up,
                    _right.Side ? previous.YawNegative : previous.YawPositive), rightLocal.Origin);
                var leftPrevious = previous.Mirror();
                var leftCandidate = new Transform3D(new Basis(Vector3.Up,
                    _left.Side ? leftPrevious.YawNegative : leftPrevious.YawPositive), leftLocal.Origin);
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
            (r, l) = EyeAlgorithm(
                p with
                {
                    Gain = 0
                },
                lp with
                {
                    Gain = 0
                },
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
            if (p.Algorithm is 6 or 7)
            {
                bool copiedRegion = Region(
                    p,
                    new Transform3D(Basis.Identity, r.Origin),
                    rightParent,
                    rightTarget,
                    rc,
                    true).Inside ||
                    Region(
                        lp,
                        new Transform3D(Basis.Identity, l.Origin),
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

        return (r, l);
    }

    private (Transform3D, Transform3D) EyeAlgorithm(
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
        if (p.Algorithm is not (5 or 6 or 7))
        {
            var result = (Instant(
                p,
                r,
                rp,
                rt,
                rc,
                dt,
                _right.Damped),
                Instant(
                    lp,
                    l,
                    lparent,
                    lt,
                    lc,
                    dt,
                    _left.Damped));
            if (p.Algorithm == 3 && mutateState)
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
        bool region = Region(
            p,
            new Transform3D(Basis.Identity, r.Origin),
            rp,
            rt,
            rc,
            true).Inside ||
            Region(
                lp,
                new Transform3D(Basis.Identity, l.Origin),
                lparent,
                lt,
                lc,
                true).Inside;
        if (p.Algorithm == 5)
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

                return (_right.Cached, _left.Cached);
            }
            // 0x5CD700 constructs one shared pitch from the right target, then applies each side's yaw.
            var v = new Transform3D(Basis.Identity, r.Origin).AffineInverse() * (rp.AffineInverse() * rt);
            var pitch = Axis(new Vector3(0, -v.Y, v.Z), Vector3.Back,
                v.Y >= 0 ? p.PitchPositive : -p.PitchNegative).Rotation;

            return (new Transform3D(new Basis(Vector3.Up, _right.Side ? p.YawNegative : p.YawPositive) * pitch, r.Origin),
                new Transform3D(new Basis(Vector3.Up, _left.Side ? lp.YawNegative : lp.YawPositive) * pitch, l.Origin));
        }
        bool active = _eyesRegion;
        if (mutateState && region != active)
        {
            _eyesRegion = region;
            BeginEyeTransition(region ? p.Algorithm == 7 ? 0 : p.EnterDuration : p.ReturnDuration,
                region ? p.EnterDelay : p.ReturnDelay);
        }
        if (!active)
        {
            return (new Transform3D(Basis.Identity, r.Origin), new Transform3D(Basis.Identity, l.Origin));
        }

        int algorithm = p.Algorithm == 7 ? 3 : 2;
        var tracked = (Instant(
            p with
            {
                Algorithm = algorithm
            },
            r,
            rp,
            rt,
            rc,
            dt,
            _right.Damped,
            wrap: false),
            Instant(
                lp with
                {
                    Algorithm = algorithm
                },
                l,
                lparent,
                lt,
                lc,
                dt,
                _left.Damped,
                wrap: false));
        if (algorithm == 3 && mutateState)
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
            _clock.Reset(next.Algorithm == 3 ? 0 : old.Duration, old.Delay);
            _away = false;
            if (next.Algorithm == 5)
            {
                var candidate = new Transform3D(new Basis(Vector3.Up, Side ? old.YawNegative : old.YawPositive), source.Origin);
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
            _region = Region(
                old,
                new Transform3D(Basis.Identity, source.Origin),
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
            var result = Evaluate(
                transition ? p with
                {
                    Gain = 0
                } : p,
                source,
                parent,
                target,
                convergence,
                dt,
                !transition);
            if (transition)
            {
                Cached = result;
                result = Previous.InterpolateWith(result, _clock.Advance(dt));
                // The single transition wrapper shares byte +0x38 with mode-5's state.
                if (p.Algorithm == 5)
                {
                    _away = _clock.Active;
                }
                // 0x5CC389..5CC39B: the copy may cross a region during a fade.
                // Re-dispatch live state immediately, using the just blended working local.
                if (p.Algorithm is 6 or 7 && Region(
                    p,
                    new Transform3D(Basis.Identity, result.Origin),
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
            if (p.Algorithm is not (5 or 6 or 7))
            {
                var result = Instant(
                    p,
                    source,
                    parent,
                    target,
                    convergence,
                    dt,
                    Damped);
                if (p.Algorithm == 3 && mutate)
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
            var region = Region(
                p,
                p.Algorithm == 5 ? Cached : new Transform3D(Basis.Identity, source.Origin),
                parent,
                target,
                convergence,
                p.Algorithm != 5,
                divideByDistance: p.Algorithm == 5);
            if (p.Algorithm == 5)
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
                _clock.Reset(region.Inside ? p.Algorithm == 7 ? 0 : p.EnterDuration : p.ReturnDuration,
                    region.Inside ? p.EnterDelay : p.ReturnDelay);
            }
            if (!active)
            {
                return source;
            }

            var tracked = Instant(
                p with
                {
                    Algorithm = p.Algorithm == 7 ? 3 : 2
                },
                source,
                parent,
                target,
                convergence,
                dt,
                Damped,
                wrap: false);
            if (p.Algorithm == 7 && mutate)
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
            case 0:
                return source;
            case 1:
                return new Transform3D(Basis.Identity, source.Origin);
            case 2:
                return Bounded(
                    p,
                    source,
                    parent,
                    target,
                    convergence,
                    wrap);
            case 3:
                return previous.InterpolateWith(Bounded(
                    p,
                    source,
                    parent,
                    target,
                    convergence,
                    wrap),
                    Math.Min(1, dt * p.Gain * 0.004999999888241291f));
            case 4:
                return Projected(
                    p,
                    source,
                    parent,
                    target);
            default:
                throw new InvalidOperationException("Stateful gaze algorithm requires its controller.");
        }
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

        float scale = 0.5f + 0.5f * Mathf.Clamp(distance, 0, 50) * 0.02f;
        var yaw = Axis(new Vector3(v.X, 0, v.Z), Vector3.Back, -1);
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
            pitch = Axis(new Vector3(0, u.Y, u.Z), Vector3.Back,
                u.Y < 0 ? p.PitchPositive : -p.PitchNegative).Rotation;
        }
        Basis y = yaw.Axis.LengthSquared() > 0.0010000000474974513
            ? new Basis(yaw.Axis, angle) : Basis.FromScale(Lengths(source.Basis));

        return new Transform3D(y * pitch, source.Origin);
    }

    internal static Transform3D Projected(
        Parameters p,
        Transform3D source,
        Transform3D parent,
        Vector3 target)
    {
        var world = parent * new Transform3D(Basis.Identity, source.Origin);
        var v = world.AffineInverse() * target;
        var yaw = Axis(new Vector3(-v.X, 0, v.Z), Vector3.Back, -1);
        float bound = v.X < 0 ? p.YawPositive : -p.YawNegative;
        float angle = ClampYaw(
            yaw.Angle,
            bound,
            true,
            strictPositive: true);
        Basis pitch = Basis.Identity;
        if (p.PitchNegative != 0 || p.PitchPositive != 0)
        {
            var unflipped = Axis(new Vector3(v.X, 0, v.Z), Vector3.Back, -1);
            var u = (world * new Transform3D(unflipped.Rotation, Vector3.Zero)).AffineInverse() * target;
            pitch = Axis(new Vector3(0, -u.Y, u.Z), Vector3.Back,
                u.Y >= 0 ? p.PitchPositive : -p.PitchNegative).Rotation;
        }
        var y = yaw.Axis.LengthSquared() > 0.0010000000474974513
            ? new Basis(yaw.Axis, angle) : Basis.FromScale(Lengths(source.Basis));

        return new Transform3D(y * pitch, source.Origin);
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

    private static (bool Inside, int Sign) Region(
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
            YawPositive = -1,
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
        float product = a.Length() * b.Length();
        float angle = product == 0 ? 0 : MathF.Acos(Mathf.Clamp(a.Dot(b) / product, -1, 1));
        float distance = measuredDistance ?? (parent * source).Origin.DistanceTo(target);
        float tolerance = divideByDistance && distance != 0 ? p.Tolerance / distance : p.Tolerance;

        return (angle <= tolerance, Math.Sign(a.X * b.Z - a.Z * b.X));
    }

    internal static Transform3D CorrectOpenness(Transform3D matrix, Parameters p, float openness)
    {
        var forward = matrix.Basis.Z;
        float length = forward.Length();
        float yaw = length == 0 ? 0 : MathF.Atan2(forward.X / length, forward.Z / length);
        float pitch = length == 0 ? 0 : -MathF.Asin(Mathf.Clamp(forward.Y / length, -1, 1));
        float e = openness * (1f / 9);
        float lower = Math.Max(p.PitchNegative, Math.Min(p.PitchPositive,
            p.PitchPositive - (p.PitchPositive - p.PitchNegative) * e * e));
        float upper = Math.Max(p.PitchNegative, p.PitchPositive);
        pitch = Math.Max(lower, Math.Min(upper, pitch));
        matrix.Basis = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch) * Basis.FromScale(Lengths(matrix.Basis));

        return matrix;
    }

    private static (Basis Rotation, Vector3 Axis, float Angle) Axis(Vector3 a, Vector3 b, float cap)
    {
        float product = a.Length() * b.Length();
        float angle = product == 0 ? 0 : MathF.Acos(Mathf.Clamp(a.Dot(b) / product, -1, 1));
        if (cap > 0 && angle > cap)
        {
            angle = cap;
        }

        var axis = b.Cross(a).Normalized();

        return (axis == Vector3.Zero ? Basis.Identity : new Basis(axis, angle), axis, angle);
    }

    private static Vector3 Lengths(Basis basis)
    {
        return new(basis.X.Length(), basis.Y.Length(), basis.Z.Length());
    }

    private static Basis UnitBasis(Basis basis)
    {
        return new(basis.X.Normalized(), basis.Y.Normalized(), basis.Z.Normalized());
    }

    // 0x50DA30: transpose native S*rest into Godot rest*S, preserving rest translation.
    internal static Transform3D EyeExpressionScale(Transform3D rest, int selector)
    {
        float factor = selector == 0 ? 1 : 0.800000011920929f;

        return rest * new Transform3D(Basis.FromScale(new Vector3(factor, 1, factor)), Vector3.Zero);
    }

    internal static uint Milliseconds(double delta)
    {
        return !double.IsFinite(delta) || delta <= 0 ? 0
        : (uint)Math.Min(delta * 1000, uint.MaxValue);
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

            double elapsed = seconds * 1000 + _fraction;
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
    private uint _clock = 25;
    private bool _phase;
    private readonly CharacterConversationGaze.MillisecondDelta _milliseconds = new();

    internal void Restart()
    {
        _clock = 25;
    }

    internal float Update(double delta)
    {
        _clock = Math.Min(50, unchecked(_clock + _milliseconds.Advance(delta)));
        float u = _clock * 0.019999999552965164f;
        const float amplitude = 0.008999999612569809f;
        float a = _phase ? amplitude : -amplitude, b = -a;
        float value = a + (b - a) * (3 - 2 * u) * u * u;
        if (_clock == 50)
        {
            _clock = 0;
            _phase = !_phase;
        }

        return value;
    }
}
