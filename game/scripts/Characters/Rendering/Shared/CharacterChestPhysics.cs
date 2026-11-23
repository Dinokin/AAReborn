using System.Text;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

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
        float[] Parameters,
        PoseMode Mode,
        SpringResponse Response,
        float Translation,
        float UpwardTranslation,
        float Rotation,
        byte Anchor,
        byte OutputHelperSlot,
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
        byte[]? presetBytes,
        int figure,
        int chestSize,
        bool clothed,
        CharacterChestFit fit)
    {
        if (presetBytes is null || figure is < 0 or >= FigureCount)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(presetBytes, writable: false);
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != PresetVersion || reader.ReadByte() != ChainCount)
            {
                return null;
            }

            var chainCounts = reader.ReadBytes(ChainCount);
            if (chainCounts.Length != ChainCount || chainCounts.Any(
                chainBoneCount => chainBoneCount is 0 or > MaximumChainBones))
            {
                return null;
            }

            var names = new string[SideCount, ChainCount][];
            for (int side = 0; side < SideCount; side++)
            {
                for (int chain = 0; chain < ChainCount; chain++)
                {
                    var frames = new string[chainCounts[chain]];
                    for (int frameNameIndex = 0; frameNameIndex < frames.Length; frameNameIndex++)
                    {
                        frames[frameNameIndex] = ReadName(reader);
                    }

                    names[side, chain] = frames;
                }
            }

            var presets = new Dictionary<int, Preset>();
            int presetCount = reader.ReadUInt16();
            if (presetCount > MaximumPresets)
            {
                return null;
            }

            for (int preset = 0; preset < presetCount; preset++)
            {
                int presetId = reader.ReadUInt16();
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
                var parsedPreset = new Preset(perChain, groups);
                presets.TryAdd(presetId, parsedPreset);
            }

            // Native 0x54AFD0 keeps the base preset's update mode and blends size endpoints.
            int alternate = clothed ? 1 : 0;
            chestSize = Math.Clamp(chestSize, 0, MaximumSize);
            int half = chestSize > SizeMidpoint ? 1 : 0;
            int lowerSizePresetId = SizePresetStart + half + PresetsPerFigure * (alternate + SideCount * figure);
            int baselinePresetId = BaselinePresetStart + PresetsPerFigure * alternate;
            if (!presets.TryGetValue(baselinePresetId, out var baseline) ||
                !presets.TryGetValue(lowerSizePresetId, out var lower))
            {
                return null;
            }
            int upperSizePresetId = lowerSizePresetId + 1;
            if (!presets.TryGetValue(upperSizePresetId, out var upper))
            {
                return null;
            }

            float blend = (chestSize - half * SizeMidpoint) * HalfSizeReciprocal;

            var sides = new Chain[SideCount][];
            for (int side = 0; side < sides.Length; side++)
            {
                var chains = new List<Chain>(ChainCount);
                for (int chainIndex = 0; chainIndex < ChainCount; chainIndex++)
                {
                    var frames = names[side, chainIndex];
                    int bone = FindBone(frames[0]);
                    if (bone < 0 || (chainIndex != TipChain && baseline.Groups[chainIndex].Mode == PoseMode.Rest))
                    {
                        continue;
                    }

                    var response = BlendGroup(
                        baseline.Groups[chainIndex],
                        lower.Groups[chainIndex],
                        upper.Groups[chainIndex],
                        blend);
                    // The native shape, roundness and direction stages only modify the ordinary bank.
                    if (alternate == 0)
                    {
                        fit.Configure(response.Parameters, chainIndex);
                    }

                    string anchorHelperName = CharacterChestFit.HelperName(frames, response.Anchor);
                    int anchor = FindBone(anchorHelperName);
                    global::System.Collections.Generic.List<global::AAReborn.Characters.Rendering.Shared.CharacterChestPhysics.Chain> sideChains = chains;
                    int drivenBoneIndex = bone;
                    global::AAReborn.Characters.Rendering.Shared.CharacterChestPhysics.Group interpolatedGroup = response;
                    global::Godot.Transform3D initialLocalPose = skeleton.GetBonePose(bone);
                    global::AAReborn.Characters.Rendering.Shared.CharacterChestPhysics.Chain createdChain = new Chain(drivenBoneIndex, interpolatedGroup, initialLocalPose)
                    {
                        AnchorRest = fit.ResolveHelper(frames, chainIndex, response.Anchor),
                        OutputRest = fit.ResolveHelper(frames, chainIndex, response.OutputHelperSlot),
                        AnchorParent = anchor < 0 ? skeleton.GetBoneParent(bone) : skeleton.GetBoneParent(anchor),
                        Mirrored = side == 1,
                        RotationReference = frames.Length > 1 ? FindBone(frames[1]) : -1,
                        TipDepth = chainIndex == TipChain ? fit.TipDepth : null,
                    };
                    sideChains.Add(createdChain);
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

    internal void KeepSpringMotion(CharacterChestPhysics previous)
    {
        if (_perChain != previous._perChain)
            return;

        for (int side = 0; side < _sides.Length; side++)
        {
            if (_sides[side].Length != previous._sides[side].Length)
                return;

            for (int index = 0; index < _sides[side].Length; index++)
            {
                var chain = _sides[side][index];
                var source = previous._sides[side][index];
                if (_skeleton.GetBoneName(chain.Bone) != previous._skeleton.GetBoneName(source.Bone) ||
                    chain.AnchorRest != source.AnchorRest || chain.OutputRest != source.OutputRest || chain.TipDepth != source.TipDepth ||
                    chain.Group != (source.Group with
                    {
                        Parameters = chain.Group.Parameters
                    }) ||
                    !chain.Group.Parameters.AsSpan().SequenceEqual(source.Group.Parameters))
                    return;
            }
        }

        _time = previous._time;
        for (int side = 0; side < _sides.Length; side++)
        {
            for (int index = 0; index < _sides[side].Length; index++)
            {
                var chain = _sides[side][index];
                var source = previous._sides[side][index];
                chain.Displacement = source.Displacement;
                chain.Velocity = source.Velocity;
                if (source.History.Count == 0)
                    continue;

                // Rebase the world-space samples so model replacement cannot act like sudden movement.
                var shift = ReadAnchor(chain).Origin - source.History[^1].Origin;
                foreach (var (time, origin) in source.History)
                    chain.History.Add((time, origin + shift));
            }
        }
        ApplyPose();
    }

    public override void _PhysicsProcess(double delta)
    {
        delta = Math.Min(delta, MaximumStepSeconds);
        if (delta <= 0)
        {
            return;
        }

        _time += delta;
        ApplyPose((float)delta);
    }

    internal void ApplyPose(float delta = 0)
    {
        // A new animation pose is distinct from the last pose this controller applied.
        foreach (var side in _sides)
        {
            foreach (var chain in side)
            {
                var currentLocalPose = _skeleton.GetBonePose(chain.Bone);
                if (!currentLocalPose.IsEqualApprox(chain.LastPose))
                {
                    chain.BasePose = currentLocalPose;
                }
            }
        }

        UpdateSides(delta);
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

                    global::AAReborn.Characters.Rendering.Shared.CharacterChestPhysics.Chain outputChain = chain;
                    global::Godot.Transform3D evaluatedLocalPose = Evaluate(chain, chain);
                    WritePose(outputChain, evaluatedLocalPose);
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
            for (int chainIndex = 0; chainIndex < side.Length; chainIndex++)
            {
                poses[chainIndex] = Evaluate(side[chainIndex], spring);
            }

            for (int chainIndex = 0; chainIndex < side.Length; chainIndex++)
            {
                WritePose(side[chainIndex], poses[chainIndex]);
            }
        }
    }

    private void Advance(Chain chain, float delta)
    {
        var springParameters = chain.Group.Parameters;
        var anchor = ReadAnchor(chain);
        float mass = springParameters[31] * MassScale;
        if (mass <= 0 || !anchor.IsFinite() || Mathf.IsZeroApprox(anchor.Basis.Determinant()))
        {
            return;
        }

        var motion = PastOrigin(chain, anchor.Origin) - anchor.Origin;
        var inverse = anchor.Basis.Inverse();
        var gravity = new Vector3(0, springParameters[24], 0);
        float maximumMotionSquared = Mathf.Max(0, springParameters[22]);
        float maximumMotion = Mathf.Sqrt(maximumMotionSquared);
        var limitedMotion = motion.LimitLength(maximumMotion);
        var acceleration = inverse * (gravity + limitedMotion * (springParameters[21] / mass));

        // The installed TTY uses a zero-length spring with a fixed second particle.
        acceleration -= chain.Displacement * (springParameters[28] / mass) + chain.Velocity * (springParameters[25] / mass);
        if (!chain.Displacement.IsZeroApprox())
        {
            var direction = chain.Displacement.Normalized();
            acceleration -= direction * (chain.Velocity.Dot(direction) * springParameters[30] / mass);
        }
        chain.Velocity += acceleration * delta;
        var displacement = chain.Displacement + chain.Velocity * delta;
        var minimumDisplacement = Vector(springParameters, 3);
        var maximumDisplacement = Vector(springParameters, 0);
        chain.Displacement = displacement.Clamp(minimumDisplacement, maximumDisplacement);
    }

    private Transform3D ReadAnchor(Chain chain)
    {
        var local = AnchorLocal(chain, chain.Group.Parameters);
        int parent = chain.AnchorRest.HasValue ? chain.AnchorParent : _skeleton.GetBoneParent(chain.Bone);

        return parent < 0 ? _skeleton.GlobalTransform * local :
            _skeleton.GlobalTransform * _skeleton.GetBoneGlobalPose(parent) * local;
    }

    private Vector3 PastOrigin(Chain chain, Vector3 currentWorldOrigin)
    {
        var history = chain.History;
        var samplePoint = (_time, currentWorldOrigin);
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
        var outputGroup = chain.Group;
        var springParameters = spring.Group.Parameters;
        var displacement = spring.Displacement;
        var anchor = AnchorLocal(chain, springParameters);
        var pose = outputGroup.Mode == PoseMode.Rest ? chain.BasePose : OutputLocal(chain, spring.Group);
        switch (outputGroup.Mode)
        {
            case PoseMode.Anchor:
                pose.Origin = anchor.Origin;
                break;
            case PoseMode.Spring:
                pose = SpringPose(
                    outputGroup,
                    springParameters,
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
        Group outputGroup,
        float[] springParameters,
        Vector3 displacement,
        Transform3D anchor,
        Transform3D pose)
    {
        var scale = Vector(springParameters, 18);
        switch (outputGroup.Response)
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
            var translationOffsetLocal = displacement * outputGroup.Translation;
            if (displacement.Y > 0)
            {
                translationOffsetLocal.Y = displacement.Y * outputGroup.UpwardTranslation;
            }

            pose.Origin = anchor * translationOffsetLocal;
            float zDisplacementLimit = translationOffsetLocal.Z > 0 ? springParameters[2] : springParameters[5];
            float ratio = zDisplacementLimit == 0 ? 0 : translationOffsetLocal.Z / zDisplacementLimit;
            float targetXyScale = springParameters[translationOffsetLocal.Z > 0 ? 35 : 34];
            float xy = Mathf.Lerp(1, targetXyScale, ratio);
            float targetZScale = springParameters[translationOffsetLocal.Z > 0 ? 32 : 33];
            float zScale = Mathf.Lerp(1, targetZScale, ratio);
            scale *= new Vector3(xy, xy, zScale);
        }

        void Rotate()
        {
            float pitch = -Angle(
                displacement.Y,
                springParameters[1],
                springParameters[4],
                springParameters[6],
                springParameters[9]) * outputGroup.Rotation;
            float yaw = Angle(
                displacement.X,
                springParameters[0],
                springParameters[3],
                springParameters[7],
                springParameters[10]) * outputGroup.Rotation;
            pose.Basis *= new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch);
        }
    }

    private void WritePose(Chain chain, Transform3D pose)
    {
        _skeleton.SetBonePose(chain.Bone, pose);
        chain.LastPose = _skeleton.GetBonePose(chain.Bone);
    }

    private static Transform3D AnchorLocal(Chain chain, float[] springParameters)
    {
        if (chain.AnchorRest is not { } rest)
        {
            return chain.BasePose;
        }

        rest.Origin += GroupTranslation(springParameters, chain.Mirrored);

        return rest;
    }

    private Transform3D OutputLocal(Chain chain, Group group)
    {
        if (chain.OutputRest is not { } rest)
        {
            return chain.BasePose;
        }

        rest.Origin += GroupTranslation(group.Parameters, chain.Mirrored);
        if (chain.Group.Mode == PoseMode.Spring)
        {
            var angles = Vector(group.Parameters, 12);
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

    private static Vector3 GroupTranslation(float[] parameters, bool mirrored)
    {
        var translation = Vector(parameters, 15);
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

    private static Vector3 Vector(float[] parameters, int firstComponentIndex)
    {
        float x = parameters[firstComponentIndex];
        float y = parameters[firstComponentIndex + 1];
        float z = parameters[firstComponentIndex + 2];

        return new(x, y, z);
    }

    private static Group BlendGroup(
        Group baseline,
        Group lower,
        Group upper,
        float blend)
    {
        var blendedParameters = new float[GroupValueCount];
        for (int parameterIndex = 0; parameterIndex < blendedParameters.Length; parameterIndex++)
        {
            blendedParameters[parameterIndex] = Mathf.Lerp(lower.Parameters[parameterIndex], upper.Parameters[parameterIndex], blend);
        }

        return baseline with
        {
            Parameters = blendedParameters,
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
        var nameByteCount = reader.ReadByte();
        var nameBytes = reader.ReadBytes(nameByteCount);
        if (nameBytes.Length != nameByteCount)
        {
            throw new EndOfStreamException();
        }

        for (int byteIndex = 0; byteIndex < nameBytes.Length; byteIndex++)
        {
            nameBytes[byteIndex] ^= byte.MaxValue;
        }

        return Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
    }

    private static void SkipName(BinaryReader reader)
    {
        global::System.IO.Stream presetStream = reader.BaseStream;
        long nameByteCount = reader.ReadByte();
        presetStream.Seek(nameByteCount, SeekOrigin.Current);
    }

    private static Group ReadGroup(BinaryReader reader)
    {
        var parameters = new float[GroupValueCount];
        for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
        {
            parameters[parameterIndex] = reader.ReadSingle();
        }

        bool correctRotation = reader.ReadByte() != 0;
        float correctionGain = reader.ReadSingle();
        bool suppressPositive = reader.ReadByte() != 0;
        var poseMode = (PoseMode)reader.ReadByte();
        byte anchor = reader.ReadByte();
        byte outputHelperSlot = reader.ReadByte();
        var response = (SpringResponse)reader.ReadByte();
        float translation = reader.ReadSingle();
        float rotation = reader.ReadSingle();
        float upward = reader.ReadSingle();
        if (parameters.Any(
            parameter => !float.IsFinite(parameter)) || !float.IsFinite(translation) ||
            !float.IsFinite(upward) || !float.IsFinite(rotation) || !float.IsFinite(correctionGain) ||
            parameters[0] < parameters[3] || parameters[1] < parameters[4] || parameters[2] < parameters[5])
        {
            throw new InvalidDataException("Invalid values in the TTY preset.");
        }

        return new Group(
            parameters,
            poseMode,
            response,
            translation,
            upward,
            rotation,
            anchor,
            outputHelperSlot,
            correctRotation,
            correctionGain,
            suppressPositive);
    }
}
