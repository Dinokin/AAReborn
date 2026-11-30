using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using static AAReborn.Formats.Reborn.CampusSnapshotFormat;

namespace AAReborn.Formats.Reborn;

internal static class CampusWorldCheckpointFormat
{
    private const int UnknownRoom = -1;
    private const int NoPartner = -1;

    internal static void Write(BinaryWriter writer, CampusWorldCheckpoint checkpoint)
    {
        WriteMap(writer, checkpoint.SchoolDay.Students, WriteStudent);
        WritePlayerTravel(writer, checkpoint.PlayerTravel);
        WriteMap(writer, checkpoint.Motions, WriteMotion);
        WriteMap(writer, checkpoint.RoomPoints, WriteRoomPoint);
        WriteLocation(writer, checkpoint.PlayerLocation);
        WriteList(writer, checkpoint.RosterOrder, WriteInt);
        WriteMap(writer, checkpoint.Locations, WriteLocation);
        WriteNullable(writer, checkpoint.PreservedPlayerPosition, WriteVector);
        WriteMap(writer, checkpoint.PendingArrivals, static (output, delay) => output.Write(delay));
        writer.Write(checkpoint.ArrivalPlayerRoom);
        WriteMap(writer, checkpoint.SundayReturnees, WriteInt);
        WriteOptional(writer, checkpoint.PairedGesture, WritePairedGesture);
    }

    internal static CampusWorldCheckpoint Read(BinaryReader reader, CampusPeriod period)
    {
        return new(new(period, ReadSeatMap(reader, ReadStudent)), ReadPlayerTravel(reader), ReadSeatMap(reader, ReadMotion), ReadSeatMap(reader, ReadRoomPoint))
        {
            PlayerLocation = ReadLocation(reader),
            RosterOrder = ReadList(reader, ReadSeat, ClassData.SeatCount),
            Locations = ReadSeatMap(reader, ReadLocation),
            PreservedPlayerPosition = ReadNullable(reader, ReadVector),
            PendingArrivals = ReadSeatMap(reader, ReadTime),
            ArrivalPlayerRoom = ReadRoom(reader),
            SundayReturnees = ReadSeatMap(reader, ReadInt),
            PairedGesture = ReadOptional(reader, ReadPairedGesture)
        };
    }

    internal static void WritePeriod(BinaryWriter writer, CampusPeriodCheckpoint checkpoint)
    {
        writer.Write(checkpoint.Elapsed);
        writer.Write(checkpoint.IdleElapsed);
        WriteNullable(writer, checkpoint.SkipDestination, static (output, period) => output.Write((int)period));
    }

    internal static CampusPeriodCheckpoint ReadPeriod(BinaryReader reader)
    {
        return new(ReadTime(reader), ReadTime(reader), ReadNullable(reader, ReadEnum<CampusPeriod>));
    }

    internal static void WriteSchoolDay(BinaryWriter writer, CampusSchoolDayCheckpoint day)
    {
        writer.Write((int)day.Period);
        WriteMap(writer, day.Students, WriteStudent);
    }

    internal static CampusSchoolDayCheckpoint ReadSchoolDay(BinaryReader reader)
    {
        return new(ReadEnum<CampusPeriod>(reader), ReadSeatMap(reader, ReadStudent));
    }

    private static void WriteStudent(BinaryWriter writer, CampusStudentCheckpoint student)
    {
        writer.Write((int)student.Outfit);
        writer.Write((int)student.Clothing);
        writer.Write(student.Room);
        WriteNullable(writer, student.Skirt, WriteInt);
        writer.Write(student.Ready);
        writer.Write(student.Bag);
        writer.Write(student.VisitedClassroom);
        writer.Write(student.OutingAbsent);
    }

    private static CampusStudentCheckpoint ReadStudent(BinaryReader reader)
    {
        return new(ReadEnum<WardrobeSlot>(reader), ReadEnum<ClothingPreviewState>(reader), ReadStudentRoom(reader))
        {
            Skirt = ReadNullable(reader, ReadInt),
            Ready = reader.ReadBoolean(),
            Bag = reader.ReadBoolean(),
            VisitedClassroom = reader.ReadBoolean(),
            OutingAbsent = reader.ReadBoolean()
        };
    }

    private static int ReadStudentRoom(BinaryReader reader)
    {
        int room = reader.ReadInt32();

        return room == UnknownRoom || Enum.IsDefined((CampusRoom)room) ? room : throw new InvalidDataException("Invalid checkpoint school-day room.");
    }

    private static void WritePlayerTravel(BinaryWriter writer, CampusPlayerTravelCheckpoint travel)
    {
        WriteList(writer, travel.Rooms, WriteInt);
        WriteList(writer, travel.Waypoints, WriteVector);
        WriteControllerMotion(writer, travel.ManualMotion);
        WriteOptional(writer, travel.ExitFrame, static (output, frame) => output.Write(frame));
        WriteNullable(writer, travel.ApproachGoal, WriteVector);
        writer.Write(travel.PursuitRefresh);
        writer.Write(travel.Arriving);
        writer.Write(travel.AdvanceRequested);
        WriteNullable(writer, travel.PursuitSeat, WriteInt);
        WriteNullable(writer, travel.QueuedPursuitSeat, WriteInt);
        WriteNullable(writer, travel.ActivityDestination, WriteInt);
        WriteNullable(writer, travel.DismissalDestination, WriteInt);
        writer.Write(travel.WalkInsideOnArrival);
    }

    private static CampusPlayerTravelCheckpoint ReadPlayerTravel(BinaryReader reader)
    {
        var travel = new CampusPlayerTravelCheckpoint(ReadList(reader, ReadRoom), ReadList(reader, ReadVector), ReadControllerMotion(reader))
        {
            ExitFrame = ReadOptional(reader, static input => input.ReadString()),
            ApproachGoal = ReadNullable(reader, ReadVector),
            PursuitRefresh = ReadTime(reader),
            Arriving = reader.ReadBoolean(),
            AdvanceRequested = reader.ReadBoolean(),
            PursuitSeat = ReadNullable(reader, ReadSeat),
            QueuedPursuitSeat = ReadNullable(reader, ReadSeat),
            ActivityDestination = ReadNullable(reader, ReadRoom),
            DismissalDestination = ReadNullable(reader, ReadRoom),
            WalkInsideOnArrival = reader.ReadBoolean()
        };

        if (travel.ExitFrame is not null && travel.Rooms.Count == 0)
            throw new InvalidDataException("A campus checkpoint door has no destination.");

        return travel;
    }

    private static void WriteMotion(BinaryWriter writer, CampusActorMotion motion)
    {
        writer.Write(motion.Walking);
        writer.Write(motion.Running);
        writer.Write(motion.Action);
        writer.Write(motion.Partner);
        WriteNullable(writer, motion.Gesture, static (output, gesture) => output.Write((int)gesture));
        writer.Write(motion.Rate);
        writer.Write((int)motion.EyeExpression);
    }

    private static CampusActorMotion ReadMotion(BinaryReader reader)
    {
        return new(reader.ReadBoolean(), reader.ReadBoolean())
        {
            Action = reader.ReadInt32(),
            Partner = ReadMotionPartner(reader),
            Gesture = ReadNullable(reader, ReadEnum<CampusGesture>),
            Rate = ReadRate(reader),
            EyeExpression = ReadEnum<CampusEyeExpression>(reader)
        };
    }

    private static int ReadMotionPartner(BinaryReader reader)
    {
        int seat = reader.ReadInt32();

        return seat == NoPartner || IsSeat(seat) ? seat : throw new InvalidDataException("Invalid checkpoint gesture partner.");
    }

    private static void WriteControllerMotion(BinaryWriter writer, CampusControllerMotion motion)
    {
        writer.Write(motion.Walking);
        writer.Write(motion.Running);
        writer.Write(motion.Rate);
    }

    private static CampusControllerMotion ReadControllerMotion(BinaryReader reader)
    {
        return new(reader.ReadBoolean(), reader.ReadBoolean(), ReadRate(reader));
    }

    private static void WriteRoomPoint(BinaryWriter writer, CampusRoomPointReservation point)
    {
        writer.Write(point.Room);
        writer.Write(point.Anchor);
    }

    private static CampusRoomPointReservation ReadRoomPoint(BinaryReader reader)
    {
        return new(ReadRoom(reader), reader.ReadString());
    }

    private static void WritePairedGesture(BinaryWriter writer, CampusPairedGestureCheckpoint gesture)
    {
        WritePairedActor(writer, gesture.Player);
        WritePairedActor(writer, gesture.Partner);
    }

    private static CampusPairedGestureCheckpoint ReadPairedGesture(BinaryReader reader)
    {
        return new(ReadPairedActor(reader), ReadPairedActor(reader));
    }

    private static void WritePairedActor(BinaryWriter writer, CampusPairedActorCheckpoint actor)
    {
        writer.Write(actor.Seat);
        WriteLocation(writer, actor.Origin);
        writer.Write(actor.MatchesRoster);
    }

    private static CampusPairedActorCheckpoint ReadPairedActor(BinaryReader reader)
    {
        return new(ReadSeat(reader), ReadLocation(reader), reader.ReadBoolean());
    }

    private static Dictionary<int, T> ReadSeatMap<T>(BinaryReader reader, Func<BinaryReader, T> read)
    {
        var map = ReadMap(reader, read);
        if (!map.Keys.All(IsSeat))
            throw new InvalidDataException("Invalid checkpoint seat map.");

        return map;
    }

    private static bool IsSeat(int seat)
    {
        return (uint)seat < ClassData.SeatCount;
    }

    private static int ReadSeat(BinaryReader reader)
    {
        int seat = reader.ReadInt32();

        return IsSeat(seat) ? seat : throw new InvalidDataException("Invalid checkpoint seat.");
    }

    private static int ReadRoom(BinaryReader reader)
    {
        return (int)ReadEnum<CampusRoom>(reader);
    }

    private static double ReadTime(BinaryReader reader)
    {
        double time = reader.ReadDouble();

        return double.IsFinite(time) ? time : throw new InvalidDataException("Invalid checkpoint campus time.");
    }

    private static float ReadRate(BinaryReader reader)
    {
        float rate = reader.ReadSingle();

        return float.IsFinite(rate) ? rate : throw new InvalidDataException("Invalid checkpoint motion rate.");
    }
}
