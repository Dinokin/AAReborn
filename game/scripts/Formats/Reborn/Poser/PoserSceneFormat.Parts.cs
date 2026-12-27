using System.Collections.Immutable;
using AAReborn.Poser;

namespace AAReborn.Formats.Reborn.Poser;

internal static partial class PoserSceneFormat
{
    private static void WriteParts(BinaryWriter writer, PoserItem item)
    {
        writer.Write(item.ParentBone);
        writer.Write(CheckCount(item.Parts.Count, MaximumItems));

        foreach ((int frame, PoserPart part) in item.Parts)
        {
            writer.Write(frame);
            WriteVector(writer, part.Position);
            WriteVector(writer, part.Rotation);
            WriteVector(writer, part.Scale);
            writer.Write(part.Hidden);
        }

        writer.Write(CheckCount(item.PropJoints.Length, MaximumItems));

        foreach (PropJoint joint in item.PropJoints)
        {
            writer.Write(joint.Frame);
            writer.Write(joint.Bone);
            WriteTransform(writer, joint.Pose);
        }
    }

    private static ImmutableArray<PropJoint> ReadJoints(BinaryReader reader, int count)
    {
        ImmutableArray<PropJoint>.Builder joints = ImmutableArray.CreateBuilder<PropJoint>(count);

        for (var index = 0; index < count; index++)
        {
            var joint = new PropJoint(reader.ReadInt32(), reader.ReadInt32(), ReadTransform(reader));

            if (joint.Frame < 0 || joint.Bone < 0 || !joint.Pose.IsFinite())
                throw new InvalidDataException("Invalid prop joint.");

            joints.Add(joint);
        }

        return joints.MoveToImmutable();
    }

    private static PoserItem ReadParts(BinaryReader reader, PoserItem item)
    {
        string bone = reader.ReadString();

        if (bone.Length != 0 && item.ParentId == Guid.Empty)
            throw new InvalidDataException("A bone attachment requires a parent.");

        int count = CheckCount(reader.ReadInt32(), MaximumItems);

        if (count == 0 && bone.Length == 0)
        {
            int jointCount = CheckCount(reader.ReadInt32(), MaximumItems);

            return jointCount == 0
                ? item
                : item with
                {
                    PropJoints = ReadJoints(reader, jointCount)
                };
        }

        ImmutableDictionary<int, PoserPart>.Builder parts = ImmutableDictionary.CreateBuilder<int, PoserPart>();

        for (var index = 0; index < count; index++)
        {
            int frame = reader.ReadInt32();
            var part = new PoserPart(ReadVector(reader), ReadVector(reader), ReadVector(reader), reader.ReadBoolean());

            if (frame < 0 || !part.Position.IsFinite() || !part.Rotation.IsFinite() || !part.Scale.IsFinite() || part.Scale.X == 0 || part.Scale.Y == 0 || part.Scale.Z == 0 || !parts.TryAdd(frame, part))
                throw new InvalidDataException("Invalid or duplicate model part.");
        }

        return item with
        {
            ParentBone = bone,
            Parts = parts.ToImmutable(),
            PropJoints = ReadJoints(reader, CheckCount(reader.ReadInt32(), MaximumItems))
        };
    }
}