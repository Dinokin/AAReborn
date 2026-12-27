using System.Collections.Immutable;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Mmd;
using Godot;
using CharacterFaceAnimation = AAReborn.Rendering.Characters.Shared.Face.CharacterFaceAnimation;

namespace AAReborn.Formats.Reborn.Poser;

internal static partial class PoserSceneFormat
{
    private const int MaximumFaceJoints = 256;

    private static void WriteFaceOptions(BinaryWriter writer, PoserItem item)
    {
        PoserFaceOptions options = item.FaceOptions;
        bool present = options.Gaze != PoserGazeMode.Manual || options.HideIrises || options.HideEyelids || !options.Emotes.IsEmpty;
        writer.Write(present);

        if (!present)
            return;

        writer.Write((byte)options.Gaze);
        Span<byte> target = stackalloc byte[GuidBytes];
        options.Target.TryWriteBytes(target);
        writer.Write(target);
        writer.Write(options.Bone);
        writer.Write(options.HideIrises);
        writer.Write(options.HideEyelids);
        writer.Write(CheckCount(options.Emotes.Count, MaximumJoints));

        foreach (string emote in options.Emotes)
            writer.Write(emote);
    }

    private static PoserItem ReadFaceOptions(BinaryReader reader, PoserItem item)
    {
        if (!reader.ReadBoolean())
            return item;

        var gaze = (PoserGazeMode)reader.ReadByte();

        if (!Enum.IsDefined(gaze))
            throw new InvalidDataException("Invalid gaze mode.");

        Span<byte> target = stackalloc byte[GuidBytes];
        reader.BaseStream.ReadExactly(target);
        string bone = reader.ReadString();
        bool hideIrises = reader.ReadBoolean();
        bool hideEyelids = reader.ReadBoolean();
        int count = CheckCount(reader.ReadInt32(), MaximumJoints);
        ImmutableHashSet<string>.Builder emotes = ImmutableHashSet.CreateBuilder<string>();

        for (var index = 0; index < count; index++)
            emotes.Add(reader.ReadString());

        return item with
        {
            FaceOptions = new PoserFaceOptions
            {
                Gaze = gaze,
                Target = new Guid(target),
                Bone = bone,
                HideIrises = hideIrises,
                HideEyelids = hideEyelids,
                Emotes = emotes.ToImmutable()
            }
        };
    }

    private static void WriteFaceSample(BinaryWriter writer, PoserFaceSample sample)
    {
        if (sample.Blend is { } blend)
        {
            writer.Write((byte)FaceSource.Blend);
            writer.Write((byte)blend.Shapes.Mouth);
            writer.Write((byte)blend.Shapes.Eyes);
            writer.Write((byte)blend.Shapes.Brow);
            writer.Write(blend.Shapes.Opening);
            writer.Write(blend.Shapes.LeftEye);
            writer.Write(blend.Shapes.RightEye);
            writer.Write(blend.Shapes.BrowOpening);

            foreach (float weight in blend.Weights)
                writer.Write(weight);
        }
        else if (sample.Position is { } position)
        {
            writer.Write((byte)FaceSource.Encounter);
            writer.Write((byte)position.Eyes);
            writer.Write((byte)position.Brow);
            writer.Write((byte)position.Mouth);
            writer.Write(position.EyeLimit);
            writer.Write(position.Blink);
            writer.Write(position.MouthLimit);
            writer.Write(position.MouthMinimum);
            writer.Write(position.MouthSample);
            writer.Write(position.Timed);
            writer.Write(position.SplitEyes);
        }
        else
        {
            writer.Write((byte)FaceSource.Joints);
        }

        writer.Write(CheckCount(sample.Joints.Length, MaximumFaceJoints));

        foreach (ref readonly PoserFaceSample.Joint joint in sample.Joints.AsSpan())
        {
            writer.Write((byte)joint.Region);
            writer.Write(joint.Name);
            WriteTransform(writer, joint.Offset);
        }
    }

    private static PoserFaceSample ReadFaceSample(BinaryReader reader)
    {
        MmdFaceMotion.Blend? blend = null;
        PoserFaceSample.Encounter? position = null;

        switch ((FaceSource)reader.ReadByte())
        {
            case FaceSource.Joints:
                break;
            case FaceSource.Blend:
                var shapes = new MmdFaceMotion.AuthoredShapes
                {
                    Mouth = CheckCount(reader.ReadByte(), PhotoFaceSettings.MouthExpressionCount - 1),
                    Eyes = CheckCount(reader.ReadByte(), PhotoFaceSettings.EyeExpressionCount - 1),
                    Brow = CheckCount(reader.ReadByte(), PhotoFaceSettings.BrowExpressionCount - 1),
                    Opening = ReadAmount(reader, 18),
                    LeftEye = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    RightEye = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    BrowOpening = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness)
                };

                var weights = new float[MmdFaceMotion.Blend.WeightCount];

                for (var index = 0; index < weights.Length; index++)
                    weights[index] = ReadAmount(reader, 1);

                blend = new MmdFaceMotion.Blend(shapes, weights);

                break;
            case FaceSource.Encounter:
                position = new PoserFaceSample.Encounter
                {
                    Eyes = reader.ReadByte(),
                    Brow = reader.ReadByte(),
                    Mouth = reader.ReadByte(),
                    EyeLimit = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    Blink = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    MouthLimit = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    MouthMinimum = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    MouthSample = reader.ReadSingle(),
                    Timed = reader.ReadBoolean(),
                    SplitEyes = reader.ReadBoolean()
                };

                PoserFaceSample.Encounter sample = position.Value;
                float start = sample.Timed ? CharacterFaceAnimation.TimedMouthStart(sample.Mouth) ?? throw new InvalidDataException("Unknown timed mouth.") : 0;
                float end = sample.Timed ? start + CharacterFaceAnimation.TimedMouthCycleFrames : 18;

                if (!(sample.MouthSample >= start && sample.MouthSample <= end))
                    throw new InvalidDataException("Invalid mouth frame.");

                break;
            default:
                throw new InvalidDataException("Invalid Poser face source.");
        }

        var joints = new PoserFaceSample.Joint[CheckCount(reader.ReadInt32(), MaximumFaceJoints)];

        for (var index = 0; index < joints.Length; index++)
        {
            var region = (PoserFaceSample.Region)reader.ReadByte();
            string name = reader.ReadString();
            Transform3D offset = ReadTransform(reader);

            if (!Enum.IsDefined(region) || !offset.IsFinite())
                throw new InvalidDataException("Invalid Poser face joint.");

            joints[index] = new PoserFaceSample.Joint(region, name, offset);
        }

        return new PoserFaceSample
        {
            Blend = blend,
            Position = position,
            Joints = joints
        };
    }

    private static float ReadAmount(BinaryReader reader, float maximum)
    {
        float amount = reader.ReadSingle();

        return amount >= 0 && amount <= maximum ? amount : throw new InvalidDataException("Invalid Poser face setting.");
    }

    private enum FaceSource : byte
    {
        Joints = 0,
        Blend = 1,
        Encounter = 2
    }
}