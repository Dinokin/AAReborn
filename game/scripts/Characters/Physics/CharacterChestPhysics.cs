using System.Text;
using Godot;

internal partial class CharacterChestPhysics : Node
{
    private sealed record Group(
        float[] Values,
        byte Mode,
        byte Response,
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
        if (bytes is null || figure is < 0 or > 2)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != 6 || reader.ReadByte() != 4)
            {
                return null;
            }

            var chainCounts = reader.ReadBytes(4);
            if (chainCounts.Length != 4 || chainCounts.Any(
                count => count is 0 or > 64))
            {
                return null;
            }

            var names = new string[2, 4][];
            for (int side = 0; side < 2; side++)
            {
                for (int chain = 0; chain < 4; chain++)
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
            if (count > 64)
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
                if (groupCount is < 4 or > 5)
                {
                    return null;
                }

                var groups = new Group[groupCount];
                for (int group = 0; group < groupCount; group++)
                {
                    groups[group] = ReadGroup(reader);
                }

                reader.ReadByte();
                presets.TryAdd(id, new Preset(perChain, groups));
            }

            // Native 0x54AFD0 keeps the base preset's update mode and blends size endpoints.
            int alternate = clothed ? 1 : 0;
            size = Math.Clamp(size, 0, 100);
            int half = size > 50 ? 1 : 0;
            int lowerId = 3 + half + 5 * (alternate + 2 * figure);
            if (!presets.TryGetValue(1 + 5 * alternate, out var baseline) ||
                !presets.TryGetValue(lowerId, out var lower) || !presets.TryGetValue(lowerId + 1, out var upper))
            {
                return null;
            }

            float blend = (size - half * 50) * 0.02f;

            var sides = new Chain[2][];
            for (int side = 0; side < sides.Length; side++)
            {
                var chains = new List<Chain>(4);
                for (int index = 0; index < 4; index++)
                {
                    var frames = names[side, index];
                    int bone = FindBone(frames[0]);
                    if (bone < 0 || (index != 3 && baseline.Groups[index].Mode == 2))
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

                    int anchor = FindBone(CharacterChestFit.HelperName(frames, response.Anchor));
                    chains.Add(new Chain(bone, response, skeleton.GetBonePose(bone))
                    {
                        AnchorRest = fit.ResolveHelper(frames, index, response.Anchor),
                        OutputRest = fit.ResolveHelper(frames, index, response.Output),
                        AnchorParent = anchor < 0 ? skeleton.GetBoneParent(bone) : skeleton.GetBoneParent(anchor),
                        Mirrored = side == 1,
                        RotationReference = frames.Length > 1 ? FindBone(frames[1]) : -1,
                        TipDepth = index == 3 ? fit.TipDepth : null,
                    });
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
                ProcessPhysicsPriority = 10,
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
        delta = Math.Min(delta, 0.1);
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

        UpdateSides((float)delta);
    }

    private void UpdateSides(float delta)
    {
        Span<Transform3D> poses = stackalloc Transform3D[4];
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

                    WritePose(chain, Evaluate(chain, chain));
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
        float mass = values[31] * 0.5f;
        if (mass <= 0 || !anchor.IsFinite() || Mathf.IsZeroApprox(anchor.Basis.Determinant()))
        {
            return;
        }

        var motion = PastOrigin(chain, anchor.Origin) - anchor.Origin;
        var inverse = anchor.Basis.Inverse();
        var acceleration = inverse * (new Vector3(0, values[24], 0) +
            motion.LimitLength(Mathf.Sqrt(Mathf.Max(0, values[22]))) * (values[21] / mass));

        // The installed TTY uses a zero-length spring with a fixed second particle.
        acceleration -= chain.Displacement * (values[28] / mass) + chain.Velocity * (values[25] / mass);
        if (!chain.Displacement.IsZeroApprox())
        {
            var direction = chain.Displacement.Normalized();
            acceleration -= direction * (chain.Velocity.Dot(direction) * values[30] / mass);
        }
        chain.Velocity += acceleration * delta;
        chain.Displacement = (chain.Displacement + chain.Velocity * delta).Clamp(Vector(values, 3), Vector(values, 0));
    }

    private Vector3 PastOrigin(Chain chain, Vector3 current)
    {
        var history = chain.History;
        history.Add((_time, current));
        double sample = _time - 0.035;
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

        return origin.Lerp(nextOrigin, (float)((sample - time) / (nextTime - time)));
    }

    private Transform3D Evaluate(Chain chain, Chain spring)
    {
        var record = chain.Group;
        var values = spring.Group.Values;
        var displacement = spring.Displacement;
        var anchor = AnchorLocal(chain, values);
        var pose = record.Mode == 2 ? chain.BasePose : OutputLocal(chain, spring.Group);
        if (record.Mode == 1)
        {
            pose.Origin = anchor.Origin;
        }
        else if (record.Mode == 0)
        {
            var scale = Vector(values, 18);
            if (record.Response != 1)
            {
                var offset = displacement * record.Translation;
                if (displacement.Y > 0)
                {
                    offset.Y = displacement.Y * record.UpwardTranslation;
                }

                pose.Origin = anchor * offset;
                float end = offset.Z > 0 ? values[2] : values[5];
                float ratio = end == 0 ? 0 : offset.Z / end;
                float xy = Mathf.Lerp(1, values[offset.Z > 0 ? 35 : 34], ratio);
                float z = Mathf.Lerp(1, values[offset.Z > 0 ? 32 : 33], ratio);
                scale *= new Vector3(xy, xy, z);
            }
            if (record.Response != 2)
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
            pose.Basis = pose.Basis.ScaledLocal(scale);
        }
        if (chain.TipDepth is { } depth)
        {
            pose.Origin.Z = depth;
        }

        return pose;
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
        if (chain.Group.Mode == 0)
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
        return new(values[index], values[index + 1], values[index + 2]);
    }

    private static Group BlendGroup(
        Group baseline,
        Group lower,
        Group upper,
        float blend)
    {
        var values = new float[36];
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
            bytes[index] ^= 0xff;
        }

        return Encoding.ASCII.GetString(bytes).TrimEnd('\0');
    }

    private static void SkipName(BinaryReader reader)
    {
        reader.BaseStream.Seek(reader.ReadByte(), SeekOrigin.Current);
    }

    private static Group ReadGroup(BinaryReader reader)
    {
        var values = new float[36];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = reader.ReadSingle();
        }

        bool correctRotation = reader.ReadByte() != 0;
        float correctionGain = reader.ReadSingle();
        bool suppressPositive = reader.ReadByte() != 0;
        byte mode = reader.ReadByte();
        byte anchor = reader.ReadByte();
        byte output = reader.ReadByte();
        byte response = reader.ReadByte();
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
