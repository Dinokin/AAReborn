using AAReborn.Content.Original;
using Godot;
using static AAReborn.Formats.Original.Models.TtyPreset;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterGlutePhysics : Node
{
    private const int SideCount = 2;
    private const int ChainCount = 2;
    private const int AnimatedPresetId = 0;
    private const int SpringPresetId = 1;

    private const int HelperOffset = 2;

    // Both BPS hip colliders follow the first glute bone on their side.
    private const int PhysicsPriority = -10;
    private const int AnchorHistoryCount = 5;
    private const int MotionDelayMilliseconds = 35;
    private const int MaximumStepMilliseconds = 100;
    private const int MillisecondsPerSecond = 1000;
    private const float SecondsPerMillisecond = 0.001f;
    private Group _animatedRoot = null!;
    private GluteAnimationSides _animatedSides;
    private Chain?[,] _chains = null!;
    private double _fractionalMilliseconds;

    private CharacterSkeleton _skeleton = null!;

    internal void BindSkeleton(CharacterSkeleton skeleton)
    {
        _skeleton = skeleton;
    }

    internal static CharacterGlutePhysics? Create(CharacterSkeleton skeleton, byte[]? bytes, IReadOnlyDictionary<string, Transform3D> rest)
    {
        if (bytes is null)
            return null;

        try
        {
            if (Decode(bytes, ChainCount) is not { } preset || !preset.Presets.TryGetValue(SpringPresetId, out Preset? spring) || !preset.Presets.TryGetValue(AnimatedPresetId, out Preset? animated))
                return null;

            var chains = new Chain?[SideCount, ChainCount];

            for (var side = 0; side < SideCount; side++)
            {
                for (var chain = 0; chain < ChainCount; chain++)
                {
                    string[] names = preset.Names[side, chain];
                    int drivenBone = skeleton.FindBone(names[0]);
                    Group group = spring.Groups[chain];

                    if (drivenBone < 0 || ReadHelper(names, group.Anchor) is not { } anchor || ReadHelper(names, group.OutputHelperSlot) is not { } output)
                        continue;

                    chains[side, chain] = new Chain(drivenBone, anchor, output.Local, group);
                }
            }

            return new CharacterGlutePhysics { Name = "GlutePhysics", ProcessPhysicsPriority = PhysicsPriority, _skeleton = skeleton, _chains = chains, _animatedRoot = animated.Groups[0] };
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return null;
        }

        Anchor? ReadHelper(string[] names, int slot)
        {
            int helper = slot + HelperOffset;

            if (helper >= names.Length || !rest.TryGetValue(names[helper], out Transform3D local))
                return null;

            int bone = skeleton.FindBone(names[helper]);

            return bone >= 0 ? new Anchor(local, skeleton.GetBoneParent(bone)) : null;
        }
    }

    public override void _Ready()
    {
        ApplyPose();
    }

    public override void _PhysicsProcess(double delta)
    {
        double milliseconds = _fractionalMilliseconds + delta * MillisecondsPerSecond;
        var elapsed = (int)milliseconds;
        _fractionalMilliseconds = milliseconds - elapsed;
        UpdateChains(Math.Min(elapsed, MaximumStepMilliseconds));
    }

    internal void SetAnimatedSides(GluteAnimationSides sides)
    {
        if (_animatedSides == sides)
            return;

        _animatedSides = sides;

        if (IsInsideTree())
            ApplyPose();
    }

    internal void ApplyPose()
    {
        UpdateChains(0);
    }

    internal void ResetForPose()
    {
        _fractionalMilliseconds = 0;

        foreach (Chain? chain in _chains)
        {
            if (chain is null)
                continue;

            if (chain.LastOutput is { } last && _skeleton.GetBonePose(chain.Bone).IsEqualApprox(last))
                _skeleton.SetBonePose(chain.Bone, chain.AuthoredPose);

            chain.LastOutput = null;
            chain.History.Clear();
            chain.HistoryTime = 0;
            chain.Spring = default;
        }

        UpdateChains(0);
    }

    private void UpdateChains(int milliseconds)
    {
        for (var side = 0; side < SideCount; side++)
        {
            bool animated = (_animatedSides & (side == 0 ? GluteAnimationSides.Left : GluteAnimationSides.Right)) != 0;

            for (var index = 0; index < ChainCount; index++)
            {
                if (_chains[side, index] is not { } chain)
                    continue;

                Transform3D current = _skeleton.GetBonePose(chain.Bone);
                bool hasOutput = chain.LastOutput is { } output && current.IsEqualApprox(output);

                if (!hasOutput)
                    chain.AuthoredPose = current;

                // Native preset zero advances the first spring with the side-wide parameters and passes the XA pose through.
                if (milliseconds > 0 && (!animated || index == 0))
                {
                    Group group = animated ? _animatedRoot : chain.Group;
                    Transform3D anchor = chain.Anchor.Local;

                    if (chain.Anchor.Parent >= 0)
                        anchor = _skeleton.GetBoneGlobalPose(chain.Anchor.Parent) * anchor;

                    anchor = _skeleton.GlobalTransform * anchor;

                    if (TtySpring.CanAdvance(anchor, group.Parameters))
                    {
                        chain.HistoryTime += milliseconds;
                        Vector3 motion = DelayedOrigin(chain, anchor.Origin) - anchor.Origin;
                        chain.Spring = chain.Spring.Advance(anchor, group.Parameters, motion, milliseconds * SecondsPerMillisecond);
                    }
                }

                if (animated)
                {
                    if (hasOutput)
                        _skeleton.SetBonePose(chain.Bone, chain.AuthoredPose);

                    chain.LastOutput = null;
                }
                else
                {
                    // Forward propagation lets the second anchor follow the first glute bone in the same update.
                    Transform3D pose = chain.Spring.Evaluate(chain.Group, chain.Group.Parameters, chain.Anchor.Local, chain.Output);
                    _skeleton.SetBonePose(chain.Bone, pose);
                    chain.LastOutput = _skeleton.GetBonePose(chain.Bone);
                }
            }
        }
    }

    private static Vector3 DelayedOrigin(Chain chain, Vector3 origin)
    {
        List<AnchorSample> history = chain.History;

        if (history.Count == AnchorHistoryCount)
            history.RemoveAt(0);

        history.Add(new AnchorSample(chain.HistoryTime, origin));
        int target = chain.HistoryTime - MotionDelayMilliseconds;

        if (history.Count == 1 || (history.Count < AnchorHistoryCount && target <= history[0].Time))
            return history[0].Origin;

        int next = history.Count - 1;

        while (next > 1 && history[next - 1].Time >= target)
            next--;

        AnchorSample older = history[next - 1];
        AnchorSample newer = history[next];

        return older.Origin.Lerp(newer.Origin, (float)(target - older.Time) / (newer.Time - older.Time));
    }

    private readonly record struct Anchor(Transform3D Local, int Parent);
    private readonly record struct AnchorSample(int Time, Vector3 Origin);

    private sealed class Chain(int bone, Anchor anchor, Transform3D output, Group group)
    {
        internal readonly Anchor Anchor = anchor;
        internal readonly int Bone = bone;
        internal readonly Group Group = group;
        internal readonly List<AnchorSample> History = new(AnchorHistoryCount);
        internal readonly Transform3D Output = output;
        internal Transform3D AuthoredPose;
        internal int HistoryTime;
        internal Transform3D? LastOutput;
        internal TtySpring Spring;
    }
}