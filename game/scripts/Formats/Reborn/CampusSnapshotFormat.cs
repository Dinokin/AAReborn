using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Formats.Reborn;

internal static partial class CampusSnapshotFormat
{
    internal const int MaximumCollectionItems = 65536;

    internal static void WriteList<T>(BinaryWriter writer, IReadOnlyCollection<T> items, Action<BinaryWriter, T> write)
    {
        writer.Write(items.Count);
        foreach (var item in items)
            write(writer, item);
    }

    internal static T[] ReadList<T>(BinaryReader reader, Func<BinaryReader, T> read, int maximum = MaximumCollectionItems)
    {
        var items = new T[ReadCount(reader, maximum)];
        for (int index = 0; index < items.Length; index++)
            items[index] = read(reader);

        return items;
    }

    internal static void WriteMap<T>(BinaryWriter writer, IReadOnlyDictionary<int, T> items, Action<BinaryWriter, T> write)
    {
        writer.Write(items.Count);
        foreach (var (key, item) in items)
        {
            writer.Write(key);
            write(writer, item);
        }
    }

    internal static Dictionary<int, T> ReadMap<T>(BinaryReader reader, Func<BinaryReader, T> read, int maximum = ClassData.SeatCount)
    {
        int count = ReadCount(reader, maximum);
        var items = new Dictionary<int, T>(count);
        for (int index = 0; index < count; index++)
            if (!items.TryAdd(reader.ReadInt32(), read(reader)))
                throw new InvalidDataException("Duplicate campus checkpoint entry.");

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

    internal static T? ReadNullable<T>(BinaryReader reader, Func<BinaryReader, T> read) where T : struct
    {
        return reader.ReadBoolean() ? read(reader) : null;
    }

    internal static void WriteOptional<T>(BinaryWriter writer, T? item, Action<BinaryWriter, T> write) where T : class
    {
        writer.Write(item is not null);
        if (item is not null)
            write(writer, item);
    }

    internal static T? ReadOptional<T>(BinaryReader reader, Func<BinaryReader, T> read) where T : class
    {
        return reader.ReadBoolean() ? read(reader) : null;
    }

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

    internal static Transform3D ReadPose(BinaryReader reader)
    {
        return new(new Basis(ReadVector(reader), ReadVector(reader), ReadVector(reader)), ReadVector(reader));
    }

    internal static void WriteLocation(BinaryWriter writer, CampusActorLocation location)
    {
        writer.Write(location.Room);
        WritePose(writer, location.Pose);
    }

    internal static CampusActorLocation ReadLocation(BinaryReader reader)
    {
        return new(ReadRoom(reader), ReadPose(reader));
    }

    internal static int ReadRoom(BinaryReader reader)
    {
        return (int)ReadEnum<CampusRoom>(reader);
    }

    internal static int ReadSeat(BinaryReader reader)
    {
        return ReadCount(reader, ClassData.SeatCount - 1);
    }

    internal static void WriteInt(BinaryWriter writer, int number)
    {
        writer.Write(number);
    }

    internal static int ReadInt(BinaryReader reader)
    {
        return reader.ReadInt32();
    }

    internal static IdleGreetingPhase ReadIdlePosePhase(BinaryReader reader)
    {
        // AA2U scripts can write phase values outside the named idle poses.
        return (IdleGreetingPhase)reader.ReadInt32();
    }

    internal static void WritePlan(BinaryWriter writer, NpcPlan plan)
    {
        writer.Write(plan.Action);
        WriteNullable(writer, plan.TargetSeat, WriteInt);
        writer.Write(plan.Room);
        WriteNullable(writer, plan.AboutSeat, WriteInt);
        WriteNullable(writer, plan.OrdinaryGroup, WriteInt);
        WriteNullable(writer, plan.OrderRoom, WriteInt);
        WriteNullable(writer, plan.DisplacedCommand, WriteCommand);
    }

    internal static NpcPlan ReadPlan(BinaryReader reader)
    {
        return new(reader.ReadInt32(), ReadNullable(reader, ReadInt), reader.ReadInt32(), ReadNullable(reader, ReadInt))
        {
            OrdinaryGroup = ReadNullable(reader, ReadInt),
            OrderRoom = ReadNullable(reader, ReadInt),
            DisplacedCommand = ReadNullable(reader, ReadCommand)
        };
    }

    internal static void WriteCommand(BinaryWriter writer, CampusDeferredCommand command)
    {
        writer.Write(command.Action);
        WriteNullable(writer, command.AboutSeat, WriteInt);
        writer.Write(command.Group);
    }

    internal static CampusDeferredCommand ReadCommand(BinaryReader reader)
    {
        return new(reader.ReadInt32(), ReadNullable(reader, ReadInt), reader.ReadInt32());
    }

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

    internal static CampusSocialOutcome ReadOutcome(BinaryReader reader)
    {
        return new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), ReadNullable(reader, ReadInt))
        {
            ReplyFlags = (CampusEncounterReplyFlags)reader.ReadInt32()
        };
    }

    internal static void WriteGroup(BinaryWriter writer, CampusGroupTask group)
    {
        writer.Write(group.ActionId);
        writer.Write(group.Initiator);
        writer.Write(group.DestinationRoom);
        WriteList(writer, group.Participants, WriteInt);
        writer.Write(group.Deadline);
        WriteNullable(writer, group.SubjectSeat, WriteInt);
        WriteList(writer, group.Encounters, WriteEncounter);
        writer.Write(group.PlayerResponded);
    }

    internal static CampusGroupTask ReadGroup(BinaryReader reader)
    {
        int action = reader.ReadInt32();
        int initiator = ReadSeat(reader);
        int destination = ReadRoom(reader);
        int[] participants = ReadList(reader, ReadSeat, ClassData.SeatCount);
        double deadline = reader.ReadDouble();
        if (!double.IsFinite(deadline) || deadline < 0)
            throw new InvalidDataException("Invalid saved group deadline.");

        return new(action, initiator, destination, participants, deadline)
        {
            SubjectSeat = ReadNullable(reader, ReadSeat),
            Encounters = ReadList(reader, ReadEncounter, ClassData.SeatCount),
            PlayerResponded = reader.ReadBoolean()
        };
    }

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

    internal static CampusEncounterRequest ReadEncounter(BinaryReader reader)
    {
        return new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), ReadEnum<CampusEncounterRoute>(reader), ReadNullable(reader, ReadInt), (CampusEncounterReplyFlags)reader.ReadInt32())
        {
            ModuleStarted = reader.ReadBoolean()
        };
    }
}
