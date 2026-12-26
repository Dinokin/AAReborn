using System.IO.Hashing;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Formats.Reborn;

internal static partial class PoserSceneFormat
{
    private static void WriteSession(BinaryWriter writer, PoserScene scene)
    {
        Span<byte> id = stackalloc byte[GuidBytes];
        writer.Write(scene.Session is not null);

        if (scene.Session is { } session)
        {
            WriteTransform(writer, session.View);
            writer.Write(session.Fov);
            writer.Write(session.Frame);
            writer.Write(session.Previewing);
            writer.Write(session.Watching);
            session.Cover.TryWriteBytes(id);
            writer.Write(id);
            session.Selection.TryWriteBytes(id);
            writer.Write(id);
        }

        foreach (PoserItem item in scene.Items)
        {
            if (item.Kind != PoserItemKind.Character)
                continue;

            writer.Write(CheckCount(item.Pose.LockedBones.Count, MaximumJoints));

            foreach (string bone in item.Pose.LockedBones)
                writer.Write(bone);

            if (scene.Session is { } state && state.Physics.TryGetValue(item.Id, out byte[]? simulation))
            {
                writer.Write(simulation.Length);
                writer.Write(XxHash32.HashToUInt32(simulation));
                writer.Write(simulation);
            }
            else
            {
                writer.Write(0);
            }
        }
    }

    private static PoserSession? ReadSession(BinaryReader reader, PoserItem[] items)
    {
        PoserSession? session = null;

        if (reader.ReadBoolean())
        {
            session = new PoserSession(ReadTransform(reader), reader.ReadSingle(), reader.ReadDouble(), reader.ReadBoolean(), reader.ReadBoolean(), new Guid(reader.ReadBytes(GuidBytes)), new Guid(reader.ReadBytes(GuidBytes)), []);
            if (!session.View.IsFinite() || !Mathf.IsEqualApprox(session.View.Basis.Determinant(), 1f) || session.Fov is not (>= PoserItem.MinimumFov and <= PoserItem.MaximumFov) || !double.IsFinite(session.Frame) || session.Frame < 0)
                throw new InvalidDataException("Invalid scene camera or time.");
        }

        for (int index = 0; index < items.Length; index++)
        {
            PoserItem item = items[index];

            if (item.Kind != PoserItemKind.Character)
                continue;

            int count = CheckCount(reader.ReadInt32(), MaximumJoints);

            if (count > 0)
            {
                var locks = new HashSet<string>(count, StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                    locks.Add(reader.ReadString());

                items[index] = item with { Pose = item.Pose with { LockedBones = locks } };
            }

            int length = CheckCount(reader.ReadInt32(), MaximumSceneBytes);

            if (length == 0)
                continue;

            uint checksum = reader.ReadUInt32();
            if (session is null || length > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("Invalid simulation length.");

            byte[] simulation = reader.ReadBytes(length);

            if (XxHash32.HashToUInt32(simulation) != checksum)
                throw new InvalidDataException("Damaged character simulation.");

            session.Physics.Add(item.Id, simulation);
        }

        return session;
    }
}