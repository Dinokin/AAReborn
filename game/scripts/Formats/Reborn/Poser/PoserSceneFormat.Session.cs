using System.IO.Hashing;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Formats.Reborn.Poser;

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
            writer.Write(session.Recovery.Frame);
            writer.Write(session.Recovery.Obstructed);
            writer.Write(session.Recovery.Source);
            writer.Write(session.Recovery.Fraction);
        }

        foreach (PoserItem item in scene.Items)
        {
            if (item.Kind == PoserItemKind.Object)
                WriteParts(writer, item);

            if (item.Kind != PoserItemKind.Character)
                continue;

            WriteClothing(writer, item);
            WriteFaceOptions(writer, item);
            writer.Write(item.Lighting is not null);

            if (item.Lighting is { } lighting)
            {
                WriteLight(writer, lighting.Ambient);
                WriteLight(writer, lighting.Shadow);
                WriteLight(writer, lighting.Rim);
            }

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

    private static void WriteLight(BinaryWriter writer, ActorLight light)
    {
        WriteVector(writer, new Vector3(light.Tint.R, light.Tint.G, light.Tint.B));
        writer.Write(light.Strength);
    }

    private static ActorLight ReadLight(BinaryReader reader, int maximum)
    {
        Vector3 tint = ReadVector(reader);
        float strength = reader.ReadSingle();

        if (!tint.IsFinite() || tint.Clamp(Vector3.Zero, Vector3.One) != tint || !(strength >= 0 && strength <= maximum))
            throw new InvalidDataException("Invalid character lighting.");

        return new ActorLight(new Color(tint.X, tint.Y, tint.Z), strength);
    }

    private static PoserSession? ReadSession(BinaryReader reader, PoserItem[] items, int outfits)
    {
        PoserSession? session = null;

        if (reader.ReadBoolean())
        {
            session = new PoserSession(ReadTransform(reader), reader.ReadSingle(), reader.ReadDouble(), reader.ReadBoolean(), reader.ReadBoolean(), new Guid(reader.ReadBytes(GuidBytes)), new Guid(reader.ReadBytes(GuidBytes)), [])
            {
                Recovery = new CameraRecovery(reader.ReadDouble(), reader.ReadDouble(), reader.ReadSingle(), reader.ReadSingle())
            };

            if (session.Cover != Guid.Empty && !Array.Exists(items, item => item.Id == session.Cover && item.Kind == PoserItemKind.Camera))
                throw new InvalidDataException("The scene cover camera is missing.");

            if (session.Selection != Guid.Empty && !Array.Exists(items, item => item.Id == session.Selection))
                throw new InvalidDataException("The selected scene item is missing.");

            if (double.IsInfinity(session.Recovery.Frame) || !double.IsFinite(session.Recovery.Obstructed) || !float.IsFinite(session.Recovery.Source) || session.Recovery.Fraction is not (>= 0 and <= 1))
                throw new InvalidDataException("Invalid camera obstruction history.");

            if (!session.View.IsFinite() || !Mathf.IsEqualApprox(session.View.Basis.Determinant(), 1f) || session.Fov is not (>= PoserItem.MinimumFov and <= PoserItem.MaximumFov) || !double.IsFinite(session.Frame) || session.Frame < 0)
                throw new InvalidDataException("Invalid scene camera or time.");
        }

        for (var index = 0; index < items.Length; index++)
        {
            PoserItem item = items[index];

            if (item.Kind == PoserItemKind.Object)
                items[index] = ReadParts(reader, item);

            if (item.Kind != PoserItemKind.Character)
                continue;

            item = ReadClothing(reader, item, outfits);
            item = ReadFaceOptions(reader, item);

            if (reader.ReadBoolean())
                item = item with
                {
                    Lighting = new ActorLighting(ReadLight(reader, 4), ReadLight(reader, 1), ReadLight(reader, 4))
                };

            items[index] = item;
            int count = CheckCount(reader.ReadInt32(), MaximumJoints);

            if (count > 0)
            {
                var locks = new HashSet<string>(count, StringComparer.Ordinal);

                for (var i = 0; i < count; i++)
                    locks.Add(reader.ReadString());

                items[index] = item with
                {
                    Pose = item.Pose with
                    {
                        LockedBones = locks
                    }
                };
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