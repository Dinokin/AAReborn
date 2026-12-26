using System.Collections.Immutable;
using AAReborn.Poser;

namespace AAReborn.Formats.Reborn;

internal static partial class PoserSceneFormat
{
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
        var emotes = ImmutableHashSet.CreateBuilder<string>();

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
}