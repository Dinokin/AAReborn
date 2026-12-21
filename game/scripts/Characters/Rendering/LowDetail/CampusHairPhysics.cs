using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;
using BoneMotion = AAReborn.Formats.Original.Models.KysHairDescriptor.BoneMotion;
using CoupledRange = AAReborn.Formats.Original.Models.KysHairDescriptor.CoupledRange;

namespace AAReborn.Characters.Rendering.LowDetail;

internal sealed record CampusHairCheckpoint(CampusHairBoneCheckpoint[][] Chains);

internal sealed record CampusHairBoneCheckpoint(Vector3 Position, Vector3 PreviousPosition, Vector3 Displacement, Transform3D? LocalPose)
{
    internal required Vector3[] SamplePositions { get; init; }
    internal required uint[] SampleDurations { get; init; }
}

internal sealed unsafe class CampusHairPhysics
{
    internal const int HistoryLength = 10;

    private readonly Bone[] _bones;
    private readonly Chain[] _chains;
    private readonly CoupledRange? _coupledRange;

    private CampusHairPhysics(Bone[] bones, Chain[] chains, CoupledRange? coupledRange)
    {
        _bones = bones;
        _chains = chains;
        _coupledRange = coupledRange;
    }

    internal static CampusHairPhysics? Bind(Node3D model, byte[] descriptor)
    {
        if (KysHairDescriptor.Decode(descriptor) is not { } decoded)
            return null;

        var count = 0;

        foreach (KysHairDescriptor.Chain chain in decoded.Chains)
            count += chain.Bones.Length;

        var bones = new Bone[count];
        var chains = new Chain[decoded.Chains.Length];
        var offset = 0;

        for (var index = 0; index < chains.Length; index++)
        {
            KysHairDescriptor.Chain chain = decoded.Chains[index];

            for (var boneIndex = 0; boneIndex < chain.Bones.Length; boneIndex++)
            {
                KysHairDescriptor.Bone bone = chain.Bones[boneIndex];

                if (model.FindChild(bone.Frame, owned: false) is not Node3D frame)
                    return null;

                ref Bone bound = ref bones[offset + boneIndex];
                bound.Frame = frame.GetInstanceId();
                bound.Rest = frame.Transform;
                bound.Motion = bone.Motion;
            }

            Node3D? direction = chain.DirectionFrame.Length == 0 ? null : model.FindChild(chain.DirectionFrame, owned: false) as Node3D;
            chains[index] = new Chain(direction?.GetInstanceId() ?? 0, offset, chain.Bones.Length);
            offset += chain.Bones.Length;
        }

        return new CampusHairPhysics(bones, chains, decoded.Coupling);
    }

    internal void Initialize()
    {
        Simulate(null);
    }

    internal void Step(uint milliseconds)
    {
        Simulate(milliseconds);
    }

    private void Simulate(uint? milliseconds)
    {
        var api = (HairApi*)NativeAnimation.CampusHair;

        fixed (Bone* bones = _bones)
        {
            fixed (Chain* chains = _chains)
            {
                var hair = new Hair((nint)bones, (nint)chains, _chains.Length, _coupledRange?.First ?? 0, _coupledRange?.Last ?? -1, _coupledRange?.IncludeEnds == true ? 1 : 0);
                int applied = milliseconds is { } duration ? api->Step(hair, duration) : api->Initialize(hair);

                if (applied == 0)
                    throw new InvalidOperationException("Campus hair frame is unavailable.");
            }
        }
    }

    internal CampusHairCheckpoint CaptureCheckpoint()
    {
        var chains = new CampusHairBoneCheckpoint[_chains.Length][];

        for (var chainIndex = 0; chainIndex < chains.Length; chainIndex++)
        {
            Chain chain = _chains[chainIndex];
            var saved = new CampusHairBoneCheckpoint[chain.Count];

            for (var boneIndex = 0; boneIndex < saved.Length; boneIndex++)
                saved[boneIndex] = _bones[chain.Offset + boneIndex].CaptureCheckpoint(boneIndex + 1 < saved.Length);

            chains[chainIndex] = saved;
        }

        return new CampusHairCheckpoint(chains);
    }

    internal void RestoreCheckpoint(CampusHairCheckpoint checkpoint)
    {
        if (checkpoint.Chains.Length != _chains.Length)
            return;

        for (var chainIndex = 0; chainIndex < _chains.Length; chainIndex++)
        {
            Chain chain = _chains[chainIndex];
            CampusHairBoneCheckpoint[] saved = checkpoint.Chains[chainIndex];

            if (saved.Length != chain.Count)
                continue;

            for (var boneIndex = 0; boneIndex < saved.Length; boneIndex++)
                _bones[chain.Offset + boneIndex].RestoreCheckpoint(saved[boneIndex]);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HairApi
    {
        internal delegate* unmanaged[Cdecl]<in Hair, int> Initialize;
        internal delegate* unmanaged[Cdecl]<in Hair, uint, int> Step;
    }

    private readonly record struct Hair(nint Bones, nint Chains, int Count, int First, int Last, int IncludeEnds);
    private readonly record struct Chain(ulong Direction, int Offset, int Count);

    [InlineArray(HistoryLength)]
    private struct History<T> where T : unmanaged
    {
        private T _first;
    }

    private struct Bone
    {
        internal ulong Frame;
        internal Transform3D Rest;
        internal BoneMotion Motion;
        internal Vector3 Position;
        internal Vector3 PreviousPosition;
        internal Vector3 Displacement;
        internal float RestLength;
        internal float NextChainDistance;
        internal float PreviousChainDistance;
        private int _latest;
        private History<Vector3> _samples;
        private History<uint> _durations;

        private readonly Node3D FrameNode => (Node3D)GodotObject.InstanceFromId(Frame)!;

        internal CampusHairBoneCheckpoint CaptureCheckpoint(bool storesLocalPose)
        {
            var samplePositions = new Vector3[HistoryLength];
            var sampleDurations = new uint[HistoryLength];

            for (var index = 0; index < HistoryLength; index++)
            {
                int source = (_latest + index) % HistoryLength;
                samplePositions[index] = _samples[source];
                sampleDurations[index] = _durations[source];
            }

            return new CampusHairBoneCheckpoint(Position, PreviousPosition, Displacement, storesLocalPose ? FrameNode.Transform : null)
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
            checkpoint.SamplePositions.AsSpan().CopyTo(_samples);
            checkpoint.SampleDurations.AsSpan().CopyTo(_durations);

            if (checkpoint.LocalPose is { } pose)
                FrameNode.Transform = pose;
        }
    }
}