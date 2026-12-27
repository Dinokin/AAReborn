using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Formats.Reborn.Campus;

internal static partial class CampusSnapshotFormat
{
    internal const int MaximumCollectionItems = 65536;

    internal static void WriteList<T>(BinaryWriter writer, IReadOnlyCollection<T> items, Action<BinaryWriter, T> write)
    {
        writer.Write(items.Count);

        foreach (T item in items)
            write(writer, item);
    }

    internal static T[] ReadList<T>(BinaryReader reader, Func<BinaryReader, T> read, int maximum = MaximumCollectionItems)
    {
        var items = new T[ReadCount(reader, maximum)];

        for (var index = 0; index < items.Length; index++)
            items[index] = read(reader);

        return items;
    }

    internal static void WriteMap<T>(BinaryWriter writer, IReadOnlyDictionary<int, T> items, Action<BinaryWriter, T> write)
    {
        writer.Write(items.Count);

        foreach ((int key, T item) in items)
        {
            writer.Write(key);
            write(writer, item);
        }
    }

    internal static Dictionary<int, T> ReadMap<T>(BinaryReader reader, Func<BinaryReader, T> read, int maximum = ClassData.SeatCount)
    {
        int count = ReadCount(reader, maximum);
        var items = new Dictionary<int, T>(count);

        for (var index = 0; index < count; index++)
        {
            if (!items.TryAdd(reader.ReadInt32(), read(reader)))
                throw new InvalidDataException("Duplicate campus checkpoint entry.");
        }

        return items;
    }

    internal static int ReadCount(BinaryReader reader, int maximum = MaximumCollectionItems)
    {
        int count = reader.ReadInt32();

        return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid campus checkpoint count.");
    }

    internal static void WriteNullable<T>(BinaryWriter writer, T? item, Action<BinaryWriter, T> write) where T : struct
    {
        writer.Write(item.HasValue);

        if (item is { } present)
            write(writer, present);
    }

    internal static T? ReadNullable<T>(BinaryReader reader, Func<BinaryReader, T> read) where T : struct => reader.ReadBoolean() ? read(reader) : null;

    internal static void WriteOptional<T>(BinaryWriter writer, T? item, Action<BinaryWriter, T> write) where T : class
    {
        writer.Write(item is not null);

        if (item is not null)
            write(writer, item);
    }

    internal static T? ReadOptional<T>(BinaryReader reader, Func<BinaryReader, T> read) where T : class => reader.ReadBoolean() ? read(reader) : null;

    internal static T ReadEnum<T>(BinaryReader reader) where T : struct, Enum
    {
        var member = (T)Enum.ToObject(typeof(T), reader.ReadInt32());

        return Enum.IsDefined(member) ? member : throw new InvalidDataException($"Invalid campus checkpoint {typeof(T).Name} value.");
    }

    internal static void WriteVector(BinaryWriter writer, Vector3 vector)
    {
        writer.Write(vector.X);
        writer.Write(vector.Y);
        writer.Write(vector.Z);
    }

    internal static Vector3 ReadVector(BinaryReader reader)
    {
        var vector = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        return vector.IsFinite() ? vector : throw new InvalidDataException("Invalid campus checkpoint position.");
    }

    internal static void WritePose(BinaryWriter writer, Transform3D pose)
    {
        WriteVector(writer, pose.Basis.X);
        WriteVector(writer, pose.Basis.Y);
        WriteVector(writer, pose.Basis.Z);
        WriteVector(writer, pose.Origin);
    }

    internal static Transform3D ReadPose(BinaryReader reader) => new(new Basis(ReadVector(reader), ReadVector(reader), ReadVector(reader)), ReadVector(reader));

    internal static void WriteLocation(BinaryWriter writer, CampusActorLocation location)
    {
        writer.Write(location.Room);
        WritePose(writer, location.Pose);
    }

    internal static CampusActorLocation ReadLocation(BinaryReader reader) => new(ReadRoom(reader), ReadPose(reader));

    internal static int ReadRoom(BinaryReader reader) => (int)ReadEnum<CampusRoom>(reader);

    internal static int ReadSeat(BinaryReader reader) => ReadCount(reader, ClassData.SeatCount - 1);

    internal static void WriteInt(BinaryWriter writer, int number)
    {
        writer.Write(number);
    }

    internal static int ReadInt(BinaryReader reader) => reader.ReadInt32();

    internal static IdleGreetingPhase ReadIdlePosePhase(BinaryReader reader) =>
        // AA2U scripts can write phase values outside the named idle poses.
        (IdleGreetingPhase)reader.ReadInt32();

    internal static void WriteOutcome(BinaryWriter writer, CampusSocialOutcome outcome)
    {
        writer.Write(outcome.Action);
        writer.Write(outcome.InitiatorSeat);
        writer.Write(outcome.RecipientSeat);
        writer.Write(outcome.Response);
        writer.Write(outcome.Score);
        writer.Write(outcome.EffectRow);
        WriteNullable(writer, outcome.AboutSeat, WriteInt);
        writer.Write((int)outcome.ReplyFlags);
    }

    internal static CampusSocialOutcome ReadOutcome(BinaryReader reader) => new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), ReadNullable(reader, ReadInt))
    {
        ReplyFlags = (CampusEncounterReplyFlags)reader.ReadInt32()
    };

    internal static void WriteEncounter(BinaryWriter writer, CampusEncounterRequest request)
    {
        writer.Write(request.ActionId);
        writer.Write(request.InitiatorSeat);
        writer.Write(request.RecipientSeat);
        writer.Write(request.EncounterRoom);
        writer.Write((int)request.Route);
        WriteNullable(writer, request.GroupActionId, WriteInt);
        writer.Write((int)request.ReplyFlags);
        writer.Write(request.ModuleStarted);
    }

    internal static CampusEncounterRequest ReadEncounter(BinaryReader reader) => new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), ReadEnum<CampusEncounterRoute>(reader), ReadNullable(reader, ReadInt), (CampusEncounterReplyFlags)reader.ReadInt32())
    {
        ModuleStarted = reader.ReadBoolean()
    };
}