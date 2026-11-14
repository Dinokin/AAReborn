using System.Text;
using Godot;

internal partial class CharacterChestPhysics : Node
{
    private const int FigureCount = 3;
    private const int SideCount = 2;
    private const int ChainCount = 4;
    private const uint PresetVersion = 6;
    private const int MaximumChainBones = 64;
    private const int MaximumPresets = 64;
    private const int MaximumGroups = 5;
    private const int MaximumSize = 100;
    private const int SizeMidpoint = 50;
    private const float HalfSizeReciprocal = 0.02f;
    private const int SizePresetStart = 3;
    private const int BaselinePresetStart = 1;
    private const int PresetsPerFigure = 5;
    private const int TipChain = 3;
    private const int PhysicsPriority = 10;
    private const double MaximumStepSeconds = 0.1;
    private const double MotionDelaySeconds = 0.035;
    private const float MassScale = 0.5f;
    private const int GroupValueCount = 36;
    private enum PoseMode : byte
    {
        Spring = 0,
        Anchor = 1,
        Rest = 2
    }

    private enum SpringResponse : byte
    {
        Combined = 0,
        RotationOnly = 1,
        TranslationOnly = 2
    }

    private sealed record Group(
        float[] Values,
        PoseMode Mode,
        SpringResponse Response,
        float Translation,
        float UpwardTranslation,
        float Rotation,
        byte Anchor,
        byte Output,
        bool CorrectRotation,
        float CorrectionGain,
        bool SuppressPositiveCorrection);

    private sealed record Preset(bool PerChain, Group[] Groups);

    private sealed class Chain(int bone, Group group, Transform3D pose)
    {
        internal readonly int Bone = bone;
        internal readonly Group Group = group;
        internal readonly List<(double Time, Vector3 Origin)> History = [];
        internal Transform3D? AnchorRest
        {
            get; init;
        }
        internal Transform3D? OutputRest
        {
            get; init;
        }
        internal int AnchorParent
        {
            get;
            init;
        } = -1;
        internal bool Mirrored
        {
            get; init;
        }
        internal int RotationReference
        {
            get;
            init;
        } = -1;
        internal float? TipDepth
        {
            get; init;
        }
        internal Transform3D BasePose = pose;
        internal Transform3D LastPose = pose;
        internal Vector3 Displacement;
        internal Vector3 Velocity;
    }

    private Skeleton3D _skeleton = null!;
    private Chain[][] _sides = [];
    private bool _perChain;
    private double _time;

    internal static CharacterChestPhysics? Create(
        Skeleton3D skeleton,
        byte[]? bytes,
        int figure,
        int size,
        bool clothed,
        CharacterChestFit fit)
    {
        if (bytes is null || figure is < 0 or >= FigureCount)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != PresetVersion || reader.ReadByte() != ChainCount)
            {
                return null;
            }

            var chainCounts = reader.ReadBytes(ChainCount);
            if (chainCounts.Length != ChainCount || chainCounts.Any(
                count => count is 0 or > MaximumChainBones))
            {
                return null;
            }

            var names = new string[SideCount, ChainCount][];
            for (int side = 0; side < SideCount; side++)
            {
                for (int chain = 0; chain < ChainCount; chain++)
                {
                    var frames = new string[chainCounts[chain]];
                    for (int other = 0; other < frames.Length; other++)
                    {
                        frames[other] = ReadName(reader);
                    }

                    names[side, chain] = frames;
                }
            }

            var presets = new Dictionary<int, Preset>();
            int count = reader.ReadUInt16();
            if (count > MaximumPresets)
            {
                return null;
            }

            for (int preset = 0; preset < count; preset++)
            {
                int id = reader.ReadUInt16();
                SkipName(reader);
                reader.ReadUInt32();
                // Native 0x5B47A0 uses the per-chain solver when this mode byte is zero.
                bool perChain = reader.ReadByte() == 0;
                int groupCount = reader.ReadByte();
                reader.ReadUInt32();
                if (groupCount is < ChainCount or > MaximumGroups)
                {
                    return null;
                }

                var groups = new Group[groupCount];
                for (int group = 0; group < groupCount; group++)
                {
                    groups[group] = ReadGroup(reader);
                }

                reader.ReadByte();
                var value = new Preset(perChain, groups);
                presets.TryAdd(id, value);
            }

            // Native 0x54AFD0 keeps the base preset's update mode and blends size endpoints.
            int alternate = clothed ? 1 : 0;
            size = Math.Clamp(size, 0, MaximumSize);
            int half = size > SizeMidpoint ? 1 : 0;
            int lowerId = SizePresetStart + half + PresetsPerFigure * (alternate + SideCount * figure);
            int baselineId = BaselinePresetStart + PresetsPerFigure * alternate;
            if (!presets.TryGetValue(baselineId, out var baseline) ||
                !presets.TryGetValue(lowerId, out var lower))
            {
                return null;
            }
            int upperId = lowerId + 1;
            if (!presets.TryGetValue(upperId, out var upper))
            {
                return null;
            }

            float blend = (size - half * SizeMidpoint) * HalfSizeReciprocal;

            var sides = new Chain[SideCount][];
            for (int side = 0; side < sides.Length; side++)
            {
                var chains = new List<Chain>(ChainCount);
                for (int index = 0; index < ChainCount; index++)
                {
                    var frames = names[side, index];
                    int bone = FindBone(frames[0]);
                    if (bone < 0 || (index != TipChain && baseline.Groups[index].Mode == PoseMode.Rest))
                    {
                        continue;
                    }

                    var response = BlendGroup(
                        baseline.Groups[index],
                        lower.Groups[index],
                        upper.Groups[index],
                        blend);
                    // The native shape, roundness and direction stages only modify the ordinary bank.
                    if (alternate == 0)
                    {
                        fit.Configure(response.Values, index);
                    }

                    string computedName = CharacterChestFit.HelperName(frames, response.Anchor);
                    int anchor = FindBone(computedName);
                    global::System.Collections.Generic.List<global::CharacterChestPhysics.Chain> receiverChains = chains;
                    int computedBone5 = bone;
                    global::CharacterChestPhysics.Group computedGroup = response;
                    global::Godot.Transform3D computedPose4 = skeleton.GetBonePose(bone);
                    global::CharacterChestPhysics.Chain computedItem = new Chain(computedBone5, computedGroup, computedPose4)
                    {
                        AnchorRest = fit.ResolveHelper(frames, index, response.Anchor),
                        OutputRest = fit.ResolveHelper(frames, index, response.Output),
                        AnchorParent = anchor < 0 ? skeleton.GetBoneParent(bone) : skeleton.GetBoneParent(anchor),
                        Mirrored = side == 1,
                        RotationReference = frames.Length > 1 ? FindBone(frames[1]) : -1,
                        TipDepth = index == TipChain ? fit.TipDepth : null,
                    };
                    receiverChains.Add(computedItem);
                }
                sides[side] = chains.ToArray();
            }
            if (sides.All(
                side => side.Length == 0))
            {
                return null;
            }

            return new CharacterChestPhysics
            {
                Name = "ChestPhysics",
                ProcessPhysicsPriority = PhysicsPriority,
                _skeleton = skeleton,
                _sides = sides,
                _perChain = baseline.PerChain,
            };
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return null;
        }

        int FindBone(string name)
        {
            return name.Length == 0 ? -1 : skeleton.FindBone(name);
        }
    }

    public override void _Ready()
    {
        UpdateSides(0);
    }

    public override void _PhysicsProcess(double delta)
    {
        delta = Math.Min(delta, MaximumStepSeconds);
        if (delta <= 0)
        {
            return;
        }

        _time += delta;

        // A new animation pose is distinct from the last pose this controller applied.
        foreach (var side in _sides)
        {
            foreach (var chain in side)
            {
                var current = _skeleton.GetBonePose(chain.Bone);
                if (!current.IsEqualApprox(chain.LastPose))
                {
                    chain.BasePose = current;
                }
            }
        }

        float computedDelta = (float)delta;
        UpdateSides(computedDelta);
    }

    private void UpdateSides(float delta)
    {
        Span<Transform3D> poses = stackalloc Transform3D[ChainCount];
        foreach (var side in _sides)
        {
            if (_perChain)
            {
                foreach (var chain in side)
                {
                    if (delta > 0)
                    {
                        Advance(chain, delta);
                    }

                    global::CharacterChestPhysics.Chain computedChain = chain;
                    global::Godot.Transform3D computedPose = Evaluate(chain, chain);
                    WritePose(computedChain, computedPose);
                }
                continue;
            }

            if (side.Length == 0)
            {
                continue;
            }

            var spring = side[0];
            if (delta > 0)
            {
                Advance(spring, delta);
            }
            // 0x5B1220 evaluates each record with group zero before propagating the side.
            for (int index = 0; index < side.Length; index++)
            {
                poses[index] = Evaluate(side[index], spring);
            }

            for (int index = 0; index < side.Length; index++)
            {
                WritePose(side[index], poses[index]);
            }
        }
    }

    private void Advance(Chain chain, float delta)
    {
        var values = chain.Group.Values;
        var local = AnchorLocal(chain, values);
        int parent = chain.AnchorRest.HasValue ? chain.AnchorParent : _skeleton.GetBoneParent(chain.Bone);
        var anchor = parent < 0 ? _skeleton.GlobalTransform * local :
            _skeleton.GlobalTransform * _skeleton.GetBoneGlobalPose(parent) * local;
        float mass = values[31] * MassScale;
        if (mass <= 0 || !anchor.IsFinite() || Mathf.IsZeroApprox(anchor.Basis.Determinant()))
        {
            return;
        }

        var motion = PastOrigin(chain, anchor.Origin) - anchor.Origin;
        var inverse = anchor.Basis.Inverse();
        var gravity = new Vector3(0, values[24], 0);
        float maximumMotionSquared = Mathf.Max(0, values[22]);
        float maximumMotion = Mathf.Sqrt(maximumMotionSquared);
        var limitedMotion = motion.LimitLength(maximumMotion);
        var acceleration = inverse * (gravity + limitedMotion * (values[21] / mass));

        // The installed TTY uses a zero-length spring with a fixed second particle.
        acceleration -= chain.Displacement * (values[28] / mass) + chain.Velocity * (values[25] / mass);
        if (!chain.Displacement.IsZeroApprox())
        {
            var direction = chain.Displacement.Normalized();
            acceleration -= direction * (chain.Velocity.Dot(direction) * values[30] / mass);
        }
        chain.Velocity += acceleration * delta;
        var displacement = chain.Displacement + chain.Velocity * delta;
        var minimum = Vector(values, 3);
        var maximum = Vector(values, 0);
        chain.Displacement = displacement.Clamp(minimum, maximum);
    }

    private Vector3 PastOrigin(Chain chain, Vector3 current)
    {
        var history = chain.History;
        var samplePoint = (_time, current);
        history.Add(samplePoint);
        double sample = _time - MotionDelaySeconds;
        while (history.Count > 2 && history[1].Time <= sample)
        {
            history.RemoveAt(0);
        }

        if (history.Count == 1 || sample <= history[0].Time)
        {
            return history[0].Origin;
        }

        var (time, origin) = history[0];
        var (nextTime, nextOrigin) = history[1];

        float progress = (float)((sample - time) / (nextTime - time));

        return origin.Lerp(nextOrigin, progress);
    }

    private Transform3D Evaluate(Chain chain, Chain spring)
    {
        var record = chain.Group;
        var values = spring.Group.Values;
        var displacement = spring.Displacement;
        var anchor = AnchorLocal(chain, values);
        var pose = record.Mode == PoseMode.Rest ? chain.BasePose : OutputLocal(chain, spring.Group);
        switch (record.Mode)
        {
            case PoseMode.Anchor:
                pose.Origin = anchor.Origin;
                break;
            case PoseMode.Spring:
                pose = SpringPose(
                    record,
                    values,
                    displacement,
                    anchor,
                    pose);
                break;
            case PoseMode.Rest:
            default:
                return ApplyTipDepth(pose, chain.TipDepth);
        }

        return ApplyTipDepth(pose, chain.TipDepth);
    }

    private static Transform3D ApplyTipDepth(Transform3D pose, float? tipDepth)
    {
        if (tipDepth is { } depth)
        {
            pose.Origin.Z = depth;
        }

        return pose;
    }

    private static Transform3D SpringPose(
        Group record,
        float[] values,
        Vector3 displacement,
        Transform3D anchor,
        Transform3D pose)
    {
        var scale = Vector(values, 18);
        switch (record.Response)
        {
            case SpringResponse.Combined:
                Translate();
                Rotate();
                break;
            case SpringResponse.RotationOnly:
                Rotate();
                break;
            case SpringResponse.TranslationOnly:
                Translate();
                break;
            default:
                Translate();
                Rotate();
                break;
        }
        pose.Basis = pose.Basis.ScaledLocal(scale);

        return pose;

        void Translate()
        {
            var offset = displacement * record.Translation;
            if (displacement.Y > 0)
            {
                offset.Y = displacement.Y * record.UpwardTranslation;
            }

            pose.Origin = anchor * offset;
            float end = offset.Z > 0 ? values[2] : values[5];
            float ratio = end == 0 ? 0 : offset.Z / end;
            float computedTo = values[offset.Z > 0 ? 35 : 34];
            float xy = Mathf.Lerp(1, computedTo, ratio);
            float computedTo2 = values[offset.Z > 0 ? 32 : 33];
            float z = Mathf.Lerp(1, computedTo2, ratio);
            scale *= new Vector3(xy, xy, z);
        }

        void Rotate()
        {
            float pitch = -Angle(
                displacement.Y,
                values[1],
                values[4],
                values[6],
                values[9]) * record.Rotation;
            float yaw = Angle(
                displacement.X,
                values[0],
                values[3],
                values[7],
                values[10]) * record.Rotation;
            pose.Basis *= new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch);
        }
    }

    private void WritePose(Chain chain, Transform3D pose)
    {
        _skeleton.SetBonePose(chain.Bone, pose);
        chain.LastPose = _skeleton.GetBonePose(chain.Bone);
    }

    private static Transform3D AnchorLocal(Chain chain, float[] values)
    {
        if (chain.AnchorRest is not { } rest)
        {
            return chain.BasePose;
        }

        rest.Origin += GroupTranslation(values, chain.Mirrored);

        return rest;
    }

    private Transform3D OutputLocal(Chain chain, Group group)
    {
        if (chain.OutputRest is not { } rest)
        {
            return chain.BasePose;
        }

        rest.Origin += GroupTranslation(group.Values, chain.Mirrored);
        if (chain.Group.Mode == PoseMode.Spring)
        {
            var angles = Vector(group.Values, 12);
            if (chain.Mirrored)
            {
                angles.Y = -angles.Y;
            }

            rest.Basis *= Basis.FromEuler(angles, EulerOrder.Yxz);
        }
        if (chain.RotationReference >= 0 && group.CorrectRotation && group.CorrectionGain != 0)
        {
            var reference = (_skeleton.GlobalTransform * _skeleton.GetBoneGlobalPose(chain.RotationReference)).Basis;
            float secondary = group.SuppressPositiveCorrection && reference.Z.Y > 0 ? 0 : reference.Z.Y;
            float angle = group.CorrectionGain * (1 - Mathf.Abs(reference.Y.Y)) *
                (-reference.X.Y + (chain.Mirrored ? -secondary : secondary));
            rest.Basis *= new Basis(Vector3.Up, angle);
        }

        return rest;
    }

    private static Vector3 GroupTranslation(float[] values, bool mirrored)
    {
        var translation = Vector(values, 15);
        if (mirrored)
        {
            translation.X = -translation.X;
        }

        return translation;
    }

    private static float Angle(
        float position,
        float upper,
        float lower,
        float upperAngle,
        float lowerAngle)
    {
        float limit = position < 0 ? lower : upper;

        return limit == 0 ? 0 : position / limit * (position < 0 ? lowerAngle : upperAngle);
    }

    private static Vector3 Vector(float[] values, int index)
    {
        float computedX = values[index];
        float computedY = values[index + 1];
        float computedZ = values[index + 2];

        return new(computedX, computedY, computedZ);
    }

    private static Group BlendGroup(
        Group baseline,
        Group lower,
        Group upper,
        float blend)
    {
        var values = new float[GroupValueCount];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = Mathf.Lerp(lower.Values[index], upper.Values[index], blend);
        }

        return baseline with
        {
            Values = values,
            Translation = Mathf.Lerp(lower.Translation, upper.Translation, blend),
            UpwardTranslation = Mathf.Lerp(lower.UpwardTranslation, upper.UpwardTranslation, blend),
            Rotation = Mathf.Lerp(lower.Rotation, upper.Rotation, blend),
            CorrectRotation = lower.CorrectRotation,
            CorrectionGain = Mathf.Lerp(lower.CorrectionGain, upper.CorrectionGain, blend),
            SuppressPositiveCorrection = lower.SuppressPositiveCorrection,
        };
    }

    private static string ReadName(BinaryReader reader)
    {
        var count = reader.ReadByte();
        var bytes = reader.ReadBytes(count);
        if (bytes.Length != count)
        {
            throw new EndOfStreamException();
        }

        for (int index = 0; index < bytes.Length; index++)
        {
            bytes[index] ^= byte.MaxValue;
        }

        return Encoding.ASCII.GetString(bytes).TrimEnd('\0');
    }

    private static void SkipName(BinaryReader reader)
    {
        global::System.IO.Stream receiverBaseStream = reader.BaseStream;
        long computedOffset = reader.ReadByte();
        receiverBaseStream.Seek(computedOffset, SeekOrigin.Current);
    }

    private static Group ReadGroup(BinaryReader reader)
    {
        var values = new float[GroupValueCount];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = reader.ReadSingle();
        }

        bool correctRotation = reader.ReadByte() != 0;
        float correctionGain = reader.ReadSingle();
        bool suppressPositive = reader.ReadByte() != 0;
        var mode = (PoseMode)reader.ReadByte();
        byte anchor = reader.ReadByte();
        byte output = reader.ReadByte();
        var response = (SpringResponse)reader.ReadByte();
        float translation = reader.ReadSingle();
        float rotation = reader.ReadSingle();
        float upward = reader.ReadSingle();
        if (values.Any(
            value => !float.IsFinite(value)) || !float.IsFinite(translation) ||
            !float.IsFinite(upward) || !float.IsFinite(rotation) || !float.IsFinite(correctionGain) ||
            values[0] < values[3] || values[1] < values[4] || values[2] < values[5])
        {
            throw new InvalidDataException("Invalid values in the TTY preset.");
        }

        return new Group(
            values,
            mode,
            response,
            translation,
            upward,
            rotation,
            anchor,
            output,
            correctRotation,
            correctionGain,
            suppressPositive);
    }
}
