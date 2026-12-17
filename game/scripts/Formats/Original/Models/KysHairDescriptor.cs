using System.Text;
using Godot;

namespace AAReborn.Formats.Original.Models;

internal sealed record KysHairDescriptor(KysHairDescriptor.Chain[] Chains, KysHairDescriptor.CoupledRange? Coupling)
{
    private const uint MaximumVersion = 5;
    private const uint DirectionFrameVersion = 2;
    private const uint AngleLimitVersion = 3;
    private const uint CoupledChainsVersion = 4;
    private const uint ColliderRadiusVersion = 5;
    private const int MaximumChains = 64;
    private const int MaximumBones = 64;
    private const int NameCodePage = 932;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(NameCodePage)!;

    internal static KysHairDescriptor? Decode(byte[] descriptor)
    {
        using var reader = new BinaryReader(new MemoryStream(descriptor, false));

        try
        {
            uint version = reader.ReadUInt32();
            uint chainCount = reader.ReadUInt32();

            if (version > MaximumVersion || chainCount is 0 or > MaximumChains)
                return null;

            var chains = new Chain[chainCount];

            for (var chainIndex = 0; chainIndex < chains.Length; chainIndex++)
            {
                int boneCount = reader.ReadByte();

                if (boneCount is 0 or > MaximumBones)
                    return null;

                var bones = new Bone[boneCount];

                for (var boneIndex = 0; boneIndex < bones.Length; boneIndex++)
                {
                    string frame = ReadName(reader);

                    float gravityScale = reader.ReadSingle();
                    float longFrameDamping = reader.ReadSingle();
                    float shortFrameDamping = reader.ReadSingle();
                    float angleLimit = version >= AngleLimitVersion ? Mathf.DegToRad(reader.ReadSingle()) : 0;

                    if (!float.IsFinite(gravityScale) || !float.IsFinite(longFrameDamping) || !float.IsFinite(shortFrameDamping) || !float.IsFinite(angleLimit))
                        return null;

                    if (version >= ColliderRadiusVersion)
                        reader.ReadSingle(); // Collision radius, used when the native collider bank exists.

                    bones[boneIndex] = new Bone(frame, new BoneMotion(gravityScale, longFrameDamping, shortFrameDamping, angleLimit));
                }

                string directionName = version >= DirectionFrameVersion ? ReadName(reader) : "";
                chains[chainIndex] = new Chain(bones, directionName);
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

                    coupledRange = new CoupledRange((int)firstCoupledBone - 1, (int)lastCoupledBone - 1, includeEnds);
                }
            }

            return reader.BaseStream.Position == reader.BaseStream.Length ? new KysHairDescriptor(chains, coupledRange) : null;
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    private static string ReadName(BinaryReader reader)
    {
        Span<byte> name = stackalloc byte[reader.ReadByte()];
        reader.BaseStream.ReadExactly(name);

        for (var index = 0; index < name.Length; index++)
            name[index] = (byte)~name[index];

        return ShiftJis.GetString(name.TrimEnd((byte)0));
    }

    internal readonly record struct BoneMotion(float GravityScale, float LongFrameDamping, float ShortFrameDamping, float AngleLimit);
    internal readonly record struct CoupledRange(int First, int Last, bool IncludeEnds);

    internal sealed record Chain(Bone[] Bones, string DirectionFrame);
    internal sealed record Bone(string Frame, BoneMotion Motion);
}