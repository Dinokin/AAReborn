using AAReborn.Formats.Original.Models;
using BoneMotion = AAReborn.Formats.Original.Models.KysHairDescriptor.BoneMotion;
using CoupledRange = AAReborn.Formats.Original.Models.KysHairDescriptor.CoupledRange;
using Godot;

namespace AAReborn.Characters.Rendering.LowDetail;

internal sealed record CampusHairCheckpoint(CampusHairBoneCheckpoint[][] Chains);

internal sealed record CampusHairBoneCheckpoint(Vector3 Position, Vector3 PreviousPosition, Vector3 Displacement, Transform3D? LocalPose)
{
    internal required Vector3[] SamplePositions { get; init; }
    internal required uint[] SampleDurations { get; init; }
}

internal sealed class CampusHairPhysics
{
    private const float Gravity = -0.98f;
    private const float MinimumRootTravel = 0.5f;
    private const float FastRootTravel = 1f;
    private const float SlowRootTransfer = 0.2f;
    private const float FastRootTransfer = 0.5f;
    private const float MaximumDisplacement = 0.5f;
    internal const int HistoryLength = 10;
    private const uint SampleAgeMs = 30;
    private const float ShortFrameMs = 16f;
    private const float FrameDampingSlope = 0.011904762f;

    private sealed class Bone(Node3D frame, BoneMotion motion)
    {
        internal Node3D Frame { get; } = frame;
        internal Node3D Parent { get; private set; } = null!;
        internal Transform3D Rest { get; } = frame.Transform;
        internal BoneMotion Motion { get; } = motion;
        internal float RestLength;
        internal float NextChainDistance;
        internal float PreviousChainDistance;
        internal Vector3 Position;
        internal Vector3 PreviousPosition;
        internal Vector3 Displacement;

        private readonly Vector3[] _samples = new Vector3[HistoryLength];
        private readonly uint[] _durations = new uint[HistoryLength];
        private int _latest;

        internal void BindParent()
        {
            RefreshParent();
            Frame.TreeEntered += RefreshParent;
        }

        private void RefreshParent()
        {
            Parent = Frame.GetParent<Node3D>();
        }

        internal void Initialize()
        {
            Position = Frame.GlobalPosition;
            PreviousPosition = Position;
            Array.Fill(_samples, Position);
        }

        internal CampusHairBoneCheckpoint CaptureCheckpoint(bool storesLocalPose)
        {
            var samplePositions = new Vector3[HistoryLength];
            var sampleDurations = new uint[HistoryLength];
            for (int index = 0; index < HistoryLength; index++)
            {
                int source = (_latest + index) % HistoryLength;
                samplePositions[index] = _samples[source];
                sampleDurations[index] = _durations[source];
            }

            return new(Position, PreviousPosition, Displacement, storesLocalPose ? Frame.Transform : null)
            {
                SamplePositions = samplePositions,
                SampleDurations = sampleDurations
            };
        }

        internal void RestoreCheckpoint(CampusHairBoneCheckpoint checkpoint)
        {
            Position = checkpoint.Position;
            PreviousPosition = checkpoint.PreviousPosition;
            Displacement = checkpoint.Displacement;
            _latest = 0;
            checkpoint.SamplePositions.CopyTo(_samples, 0);
            checkpoint.SampleDurations.CopyTo(_durations, 0);
            if (checkpoint.LocalPose is { } pose)
                Frame.Transform = pose;
        }

        internal Vector3 SampleHistory(uint milliseconds)
        {
            _latest = (_latest + HistoryLength - 1) % HistoryLength;
            _samples[_latest] = Position;
            _durations[_latest] = milliseconds;
            uint age = 0;
            int younger = _latest;
            for (int sampleIndex = 1; sampleIndex < HistoryLength; sampleIndex++)
            {
                int older = (_latest + sampleIndex) % HistoryLength;
                uint olderAge = age + _durations[younger];
                if (olderAge >= SampleAgeMs)
                {
                    float weight = (float)(SampleAgeMs - age) / _durations[younger];

                    return _samples[younger].Lerp(_samples[older], weight);
                }

                age = olderAge;
                younger = older;
            }

            return _samples[younger];
        }
    }

    private sealed record Chain(Bone[] Bones, Node3D? DirectionFrame);

    private readonly Chain[] _chains;
    private readonly CoupledRange? _coupledRange;

    private CampusHairPhysics(Chain[] chains, CoupledRange? coupledRange)
    {
        _chains = chains;
        _coupledRange = coupledRange;
    }

    internal static CampusHairPhysics? Bind(Node3D model, byte[] descriptor)
    {
        if (KysHairDescriptor.Decode(descriptor) is not { } decoded)
            return null;

        var chains = new Chain[decoded.Chains.Length];
        for (int index = 0; index < chains.Length; index++)
        {
            var chain = decoded.Chains[index];
            var bones = new Bone[chain.Bones.Length];
            for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++)
            {
                var bone = chain.Bones[boneIndex];
                if (model.FindChild(bone.Frame, owned: false) is not Node3D frame)
                    return null;

                bones[boneIndex] = new(frame, bone.Motion);
            }

            var direction = chain.DirectionFrame.Length == 0 ? null : model.FindChild(chain.DirectionFrame, owned: false) as Node3D;
            chains[index] = new(bones, direction);
        }

        foreach (var chain in chains)
            for (int index = 0; index + 1 < chain.Bones.Length; index++)
                chain.Bones[index].BindParent();

        return new(chains, decoded.Coupling);
    }

    internal void Initialize()
    {
        foreach (var chain in _chains)
        {
            var bones = chain.Bones;
            foreach (var bone in bones)
                bone.Initialize();

            for (int index = 0; index + 1 < bones.Length; index++)
                bones[index].RestLength = bones[index].Position.DistanceTo(bones[index + 1].Position);
        }

        if (_coupledRange is not { } range)
            return;

        // 5B82A0 stores the two rest distances for each ordinal in the ring.
        for (int chainIndex = 0; chainIndex < _chains.Length; chainIndex++)
        {
            var current = _chains[chainIndex].Bones;
            var next = _chains[(chainIndex + 1) % _chains.Length].Bones;
            for (int index = range.First; index <= range.Last; index++)
            {
                float distance = current[index].Position.DistanceTo(next[index].Position);
                current[index].NextChainDistance = distance;
                next[index].PreviousChainDistance = distance;
            }
        }
    }

    internal CampusHairCheckpoint CaptureCheckpoint()
    {
        var chains = new CampusHairBoneCheckpoint[_chains.Length][];
        for (int chainIndex = 0; chainIndex < chains.Length; chainIndex++)
        {
            var bones = _chains[chainIndex].Bones;
            var chain = new CampusHairBoneCheckpoint[bones.Length];
            for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++)
                chain[boneIndex] = bones[boneIndex].CaptureCheckpoint(boneIndex + 1 < bones.Length);

            chains[chainIndex] = chain;
        }

        return new(chains);
    }

    internal void RestoreCheckpoint(CampusHairCheckpoint checkpoint)
    {
        if (checkpoint.Chains.Length != _chains.Length)
            return;

        for (int chainIndex = 0; chainIndex < _chains.Length; chainIndex++)
        {
            var bones = _chains[chainIndex].Bones;
            var saved = checkpoint.Chains[chainIndex];
            if (saved.Length != bones.Length)
                continue;

            for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++)
                bones[boneIndex].RestoreCheckpoint(saved[boneIndex]);
        }
    }

    internal void Step(uint milliseconds)
    {
        for (int chainIndex = 0; chainIndex < _chains.Length; chainIndex++)
        {
            var chain = _chains[chainIndex];
            var bones = chain.Bones;
            var direction = chain.DirectionFrame?.GlobalBasis.Y.Normalized() ?? Vector3.Up;
            // DEVIATION: 5B89B0 advances CRT random state for zero force; campus hair omits those unused draws. Reason: zero-force impulses have no effect.
            foreach (var bone in bones)
            {
                bone.Position += direction * (bone.Motion.GravityScale * milliseconds * Gravity);
                bone.Position += bone.Displacement;
            }

            var root = bones[0];
            var rootPosition = root.Frame.GlobalPosition;
            var rootTravel = rootPosition - root.PreviousPosition;
            float distance = rootTravel.Length();
            if (distance >= MinimumRootTravel)
            {
                var inheritedTravel = rootTravel * (distance >= FastRootTravel ? FastRootTransfer : SlowRootTransfer);
                for (int index = 1; index < bones.Length; index++)
                    bones[index].Position += inheritedTravel;
            }

            root.Position = rootPosition;
            for (int index = 0; index < bones.Length; index++)
            {
                var bone = bones[index];
                if (index + 1 < bones.Length)
                {
                    var next = bones[index + 1];
                    var span = next.Position - bone.Position;
                    float length = span.Length();
                    if (length > bone.RestLength)
                        next.Position = bone.Position + span * (bone.RestLength / length);
                }

                if (_coupledRange is not { } range || index < range.First || index > range.Last)
                    continue;

                // 5B8F90 moves the neighbors in this order, including
                // ones whose frames have already been written this update.
                if (range.IncludeEnds || index + 1 < bones.Length)
                    CorrectNeighbor(bone, _chains[(chainIndex + 1) % _chains.Length].Bones[index], bone.NextChainDistance);
                if (range.IncludeEnds || index > 0)
                    CorrectNeighbor(bone, _chains[(chainIndex + _chains.Length - 1) % _chains.Length].Bones[index], bone.PreviousChainDistance);
            }

            WriteFrames(bones);
            foreach (var bone in bones)
            {
                var past = bone.SampleHistory(milliseconds);
                var motion = bone.Motion;
                float damping = motion.ShortFrameDamping + (motion.LongFrameDamping - motion.ShortFrameDamping) * (milliseconds - ShortFrameMs) * FrameDampingSlope;
                bone.Displacement = ((bone.Position - past) * damping).LimitLength(MaximumDisplacement);
                bone.PreviousPosition = bone.Position;
            }
        }
    }

    private static void CorrectNeighbor(Bone current, Bone neighbor, float restDistance)
    {
        var offset = neighbor.Position - current.Position;
        float distance = offset.Length();
        if (distance > 0)
            neighbor.Position += offset * ((restDistance - distance) * .5f / distance);
    }

    private static void WriteFrames(Bone[] bones)
    {
        // Native 0x5B89B0 writes only the terminal's cached world position. Its children retain their authored attachment.
        for (int index = 0; index + 1 < bones.Length; index++)
        {
            var bone = bones[index];
            var next = bones[index + 1];
            var parent = bone.Parent.GlobalTransform;
            var reference = parent * bone.Rest;
            var direction = (reference.Basis * next.Rest.Origin).Normalized();
            var target = (next.Position - bone.Position).Normalized();
            var axis = direction.Cross(target);
            if (!axis.IsZeroApprox())
            {
                float angle = Mathf.Acos(Mathf.Clamp(direction.Dot(target), -1, 1));
                if (bone.Motion.AngleLimit > 0)
                    angle = Math.Min(angle, bone.Motion.AngleLimit);

                reference.Basis = new Basis(axis.Normalized(), angle) * reference.Basis;
            }

            reference.Origin = bone.Position;
            var local = parent.AffineInverse() * reference;
            if (index == 0)
                local.Origin = bone.Rest.Origin;

            bone.Frame.Transform = local;
            // 5B92E0 feeds the constrained frame matrix into the next simulated position.
            next.Position = bone.Frame.GlobalTransform * next.Rest.Origin;
        }
    }

}
