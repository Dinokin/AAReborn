using static AAReborn.Formats.Original.Models.TtyPreset;
using static AAReborn.Characters.Rendering.Shared.TtySpring;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterChestPhysics : Node
{
    private const int FigureCount = 3;
    private const int SideCount = 2;
    private const int ChainCount = 4;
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
    private const int GroupValueCount = 36;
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

    internal void BindSkeleton(Skeleton3D skeleton)
    {
        _skeleton = skeleton;
    }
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
            if (Decode(presetBytes, ChainCount) is not { } descriptor)
                return null;

            var names = descriptor.Names;
            var presets = descriptor.Presets;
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
                    Transform3D initialLocalPose = skeleton.GetBonePose(bone);
                    Chain createdChain = new Chain(bone, response, initialLocalPose)
                    {
                        AnchorRest = fit.ResolveHelper(frames, chainIndex, response.Anchor),
                        OutputRest = fit.ResolveHelper(frames, chainIndex, response.OutputHelperSlot),
                        AnchorParent = anchor < 0 ? skeleton.GetBoneParent(bone) : skeleton.GetBoneParent(anchor),
                        Mirrored = side == 1,
                        RotationReference = frames.Length > 1 ? FindBone(frames[1]) : -1,
                        TipDepth = chainIndex == TipChain ? fit.TipDepth : null,
                    };
                    chains.Add(createdChain);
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

    internal void ResetForPose()
    {
        _time = 0;
        foreach (var side in _sides)
        {
            foreach (var chain in side)
            {
                var pose = _skeleton.GetBonePose(chain.Bone);
                if (pose.IsEqualApprox(chain.LastPose))
                    _skeleton.SetBonePose(chain.Bone, chain.BasePose);
                else
                    chain.BasePose = pose;

                chain.History.Clear();
                chain.Displacement = Vector3.Zero;
                chain.Velocity = Vector3.Zero;
            }
        }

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

                    Transform3D evaluatedLocalPose = Evaluate(chain, chain);
                    WritePose(chain, evaluatedLocalPose);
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
        if (!CanAdvance(anchor, springParameters))
        {
            return;
        }

        var motion = PastOrigin(chain, anchor.Origin) - anchor.Origin;
        var spring = new TtySpring(chain.Displacement, chain.Velocity).Advance(anchor, springParameters, motion, delta);
        chain.Displacement = spring.Displacement;
        chain.Velocity = spring.Velocity;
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
        var anchor = AnchorLocal(chain, springParameters);
        var pose = outputGroup.Mode == PoseMode.Rest ? chain.BasePose : OutputLocal(chain, spring.Group);
        switch (outputGroup.Mode)
        {
            case PoseMode.Anchor:
                pose.Origin = anchor.Origin;
                break;
            case PoseMode.Spring:
                pose = new TtySpring(spring.Displacement, spring.Velocity).Evaluate(outputGroup, springParameters, anchor, pose);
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

}
