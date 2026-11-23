using System.Text;
using Godot;
using AAReborn.Gameplay.AI;

namespace AAReborn.Characters.Rendering.LowDetail;

internal sealed class CampusHairPhysics
{
    private const uint MaximumVersion = 5;
    private const uint DirectionFrameVersion = 2;
    private const uint AngleLimitVersion = 3;
    private const uint CoupledChainsVersion = 4;
    private const uint ColliderRadiusVersion = 5;
    private const int MaximumChains = 64;
    private const int MaximumBones = 64;
    private const int NameCodePage = 932;
    private const float Gravity = -0.98f;
    private const float MinimumRootTravel = 0.5f;
    private const float FastRootTravel = 1f;
    private const float SlowRootTransfer = 0.2f;
    private const float FastRootTransfer = 0.5f;
    private const float MaximumDisplacement = 0.5f;
    private const int HistoryLength = 10;
    private const uint SampleAgeMs = 30;
    private const float ShortFrameMs = 16f;
    private const float FrameDampingSlope = 0.011904762f;
    private const int NativeForceDraws = 4;

    private readonly record struct BoneMotion(float GravityScale, float LongFrameDamping, float ShortFrameDamping, float AngleLimit);
    private readonly record struct CoupledRange(int First, int Last, bool IncludeEnds);

    private sealed class Bone(Node3D frame, BoneMotion motion)
    {
        internal Node3D Frame { get; } = frame;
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

        internal void Initialize()
        {
            Position = Frame.GlobalPosition;
            PreviousPosition = Position;
            Array.Fill(_samples, Position);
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

    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(NameCodePage)!;
    private readonly Chain[] _chains;
    private readonly CoupledRange? _coupledRange;

    private CampusHairPhysics(Chain[] chains, CoupledRange? coupledRange)
    {
        _chains = chains;
        _coupledRange = coupledRange;
    }

    internal static CampusHairPhysics? Bind(Node3D model, byte[] descriptor)
    {
        using var reader = new BinaryReader(new MemoryStream(descriptor, writable: false));
        try
        {
            uint version = reader.ReadUInt32();
            uint chainCount = reader.ReadUInt32();
            if (version > MaximumVersion || chainCount is 0 or > MaximumChains)
                return null;

            var chains = new Chain[chainCount];
            for (int chainIndex = 0; chainIndex < chains.Length; chainIndex++)
            {
                int boneCount = reader.ReadByte();
                if (boneCount is 0 or > MaximumBones)
                    return null;

                var bones = new Bone[boneCount];
                for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++)
                {
                    if (model.FindChild(ReadName(reader), owned: false) is not Node3D frame)
                        return null;

                    float gravityScale = reader.ReadSingle();
                    float longFrameDamping = reader.ReadSingle();
                    float shortFrameDamping = reader.ReadSingle();
                    float angleLimit = version >= AngleLimitVersion ? Mathf.DegToRad(reader.ReadSingle()) : 0;
                    if (!float.IsFinite(gravityScale) || !float.IsFinite(longFrameDamping) || !float.IsFinite(shortFrameDamping) || !float.IsFinite(angleLimit))
                        return null;

                    if (version >= ColliderRadiusVersion)
                        reader.ReadSingle(); // Collision radius, used when the native collider bank exists.

                    bones[boneIndex] = new(frame, new(gravityScale, longFrameDamping, shortFrameDamping, angleLimit));
                }

                string directionName = version >= DirectionFrameVersion ? ReadName(reader) : "";
                var direction = directionName.Length == 0 ? null : model.FindChild(directionName, owned: false) as Node3D;
                chains[chainIndex] = new(bones, direction);
            }

            CoupledRange? coupledRange = null;
            if (version >= CoupledChainsVersion)
            {
                uint firstCoupledBone = reader.ReadUInt32();
                uint lastCoupledBone = reader.ReadUInt32();
                bool includeEnds = reader.ReadByte() != 0;
                if (firstCoupledBone > 0 && firstCoupledBone <= lastCoupledBone)
                {
                    if (lastCoupledBone > chains.Min(chain => chain.Bones.Length))
                        return null;

                    coupledRange = new((int)firstCoupledBone - 1, (int)lastCoupledBone - 1, includeEnds);
                }
            }

            return reader.BaseStream.Position == reader.BaseStream.Length ? new(chains, coupledRange) : null;
        }
        catch (EndOfStreamException)
        {
            return null;
        }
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

    internal void Step(uint milliseconds)
    {
        for (int chainIndex = 0; chainIndex < _chains.Length; chainIndex++)
        {
            var chain = _chains[chainIndex];
            var bones = chain.Bones;
            var direction = chain.DirectionFrame?.GlobalBasis.Y.Normalized() ?? Vector3.Up;
            foreach (var bone in bones)
                bone.Position += direction * (bone.Motion.GravityScale * milliseconds * Gravity);

            // 5B89B0 takes four CRT draws even with the navigation loader's zero force magnitude.
            for (int drawIndex = 0; drawIndex < NativeForceDraws; drawIndex++)
                CampusRandom.Draw();

            foreach (var bone in bones)
                bone.Position += bone.Displacement;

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
            var parent = bone.Frame.GetParent<Node3D>().GlobalTransform;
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

    private static string ReadName(BinaryReader reader)
    {
        Span<byte> name = stackalloc byte[reader.ReadByte()];
        reader.BaseStream.ReadExactly(name);
        for (int index = 0; index < name.Length; index++)
            name[index] = (byte)~name[index];

        return ShiftJis.GetString(name).TrimEnd('\0');
    }
}
