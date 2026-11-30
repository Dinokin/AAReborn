using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Events;

namespace AAReborn.Formats.Reborn;

internal static partial class CampusSnapshotFormat
{
    internal const byte Version = 1;
    private const int MaximumPayloadBytes = 8 * 1024 * 1024;
    private const int CharacterIdBytes = 16;

    internal static CampusSnapshot? Read(ReadOnlySpan<byte> payload, CampusPeriod period)
    {
        if (payload.IsEmpty || payload.Length > MaximumPayloadBytes || payload[0] != Version)
            return null;

        using var stream = new MemoryStream(payload.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);
        try
        {
            reader.ReadByte();
            var snapshot = new CampusSnapshot(CampusWorldCheckpointFormat.ReadPeriod(reader), CampusWorldCheckpointFormat.Read(reader, period), CampusAutonomyCheckpointFormat.Read(reader), ReadPlayer(reader))
            {
                Social = ReadSocial(reader),
                Session = ReadSession(reader),
                VisibleState = ReadVisibleState(reader)
            };

            return stream.Position == stream.Length ? snapshot : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or FormatException or OverflowException)
        {
            return null;
        }
    }

    internal static void Write(BinaryWriter writer, CampusSnapshot snapshot)
    {
        writer.Write(Version);
        CampusWorldCheckpointFormat.WritePeriod(writer, snapshot.Clock);
        CampusWorldCheckpointFormat.Write(writer, snapshot.World);
        CampusAutonomyCheckpointFormat.Write(writer, snapshot.Autonomy);
        WritePlayer(writer, snapshot.Player);
        WriteSocial(writer, snapshot.Social);
        WriteSession(writer, snapshot.Session);
        WriteVisibleState(writer, snapshot.VisibleState);
    }

    private static void WriteSession(BinaryWriter writer, CampusSessionCheckpoint session)
    {
        writer.Write(session.PlaytimeMs);
        // The two former RNG words remain reserved in version 1.
        writer.Write(0UL);
        writer.Write(0UL);
        WriteMap(writer, session.CharacterIds, WriteCharacterId);
        WriteMap(writer, session.RemovedCharacterIds, WriteCharacterId);
    }

    private static CampusSessionCheckpoint ReadSession(BinaryReader reader)
    {
        double playtime = reader.ReadDouble();
        if (!double.IsFinite(playtime) || playtime < 0)
            throw new InvalidDataException("Invalid saved class playtime.");

        _ = reader.ReadUInt64();
        _ = reader.ReadUInt64();

        return new(playtime, ReadMap(reader, ReadCharacterId), ReadMap(reader, ReadCharacterId));
    }

    private static void WriteCharacterId(BinaryWriter writer, Guid characterId)
    {
        Span<byte> bytes = stackalloc byte[CharacterIdBytes];
        characterId.TryWriteBytes(bytes);
        writer.Write(bytes);
    }

    private static Guid ReadCharacterId(BinaryReader reader)
    {
        return new Guid(reader.ReadBytes(CharacterIdBytes));
    }

    private static void WritePlayer(BinaryWriter writer, CampusPlayerCheckpoint checkpoint)
    {
        WritePlayerActivities(writer, checkpoint.Activities);
        WriteTravelActions(writer, checkpoint.Travel);
        writer.Write(checkpoint.PeriodNewcomer);
        writer.Write(checkpoint.PregnancyExpulsionPending);
        writer.Write(checkpoint.AutoPlayerControl);
    }

    private static CampusPlayerCheckpoint ReadPlayer(BinaryReader reader)
    {
        return new(ReadPlayerActivities(reader), ReadTravelActions(reader), reader.ReadInt32(), reader.ReadBoolean())
        {
            AutoPlayerControl = reader.ReadBoolean()
        };
    }

    private static void WritePlayerActivities(BinaryWriter writer, CampusPlayerActivitiesCheckpoint activities)
    {
        WriteOptional(writer, activities.Departure, WriteDeparture);
        WriteNullable(writer, activities.PromisedDateOutcome, WriteInt);
        WriteOptional(writer, activities.HomeActivity, WriteOutcome);
        WriteOptional(writer, activities.SkipClass, WriteOutcome);
        WriteOptional(writer, activities.HomeEncounter, WriteEncounter);
    }

    private static CampusPlayerActivitiesCheckpoint ReadPlayerActivities(BinaryReader reader)
    {
        return new(ReadOptional(reader, ReadDeparture), ReadNullable(reader, ReadInt))
        {
            HomeActivity = ReadOptional(reader, ReadOutcome),
            SkipClass = ReadOptional(reader, ReadOutcome),
            HomeEncounter = ReadOptional(reader, ReadEncounter)
        };
    }

    private static void WriteDeparture(BinaryWriter writer, StationDeparture outing)
    {
        writer.Write(outing.ActionId);
        writer.Write(outing.Initiator);
        WriteList(writer, outing.Participants, WriteInt);
    }

    private static StationDeparture ReadDeparture(BinaryReader reader)
    {
        return new(reader.ReadInt32(), ReadSeat(reader), ReadList(reader, ReadSeat, ClassData.SeatCount));
    }

    private static void WriteTravelActions(BinaryWriter writer, CampusPlayerTravelActionsCheckpoint travel)
    {
        WriteNullable(writer, travel.ClothesArrival, WritePose);
        WriteNullable(writer, travel.ClubDeskArrival, WritePose);
        WriteNullable(writer, travel.StatueArrival, WritePose);
        WriteOptional(writer, travel.SpecialDoorEncounter, WriteEncounter);
        WriteOptional(writer, travel.SkipClassEncounter, WriteEncounter);
        WriteOptional(writer, travel.GroupEncounterApproach, WriteEncounter);
    }

    private static CampusPlayerTravelActionsCheckpoint ReadTravelActions(BinaryReader reader)
    {
        return new()
        {
            ClothesArrival = ReadNullable(reader, ReadPose),
            ClubDeskArrival = ReadNullable(reader, ReadPose),
            StatueArrival = ReadNullable(reader, ReadPose),
            SpecialDoorEncounter = ReadOptional(reader, ReadEncounter),
            SkipClassEncounter = ReadOptional(reader, ReadEncounter),
            GroupEncounterApproach = ReadOptional(reader, ReadEncounter)
        };
    }

    internal static void WriteSocial(BinaryWriter writer, CampusSocialCheckpoint social)
    {
        WriteMap(writer, social.Actors, WriteSocialActor);
        WriteList(writer, social.Recent, WriteSocialAction);
        WriteList(writer, social.Daily, WriteSocialAction);
        WriteList(writer, social.GroupCompletions, WriteCompletion);
        WriteList(writer, social.PeriodCompletions, WriteCompletion);
        var notices = social.HomeroomNotices;
        writer.Write(notices.InjurySeatA);
        writer.Write(notices.InjurySeatB);
        writer.Write(notices.DismissedTeacherPersonality);
        writer.Write(notices.NewcomerSeat);
        writer.Write(notices.DismissedTeacherName);
        WriteNullable(writer, social.HighestPopularityTier, WriteInt);
        WriteList(writer, social.MostPopularSeats, WriteInt);
        WriteList(writer, social.ChangedRelationships, WriteChangedRelationship);
    }

    internal static CampusSocialCheckpoint ReadSocial(BinaryReader reader)
    {
        return new(ReadMap(reader, ReadSocialActor), ReadList(reader, ReadSocialAction), ReadList(reader, ReadSocialAction))
        {
            GroupCompletions = ReadList(reader, ReadCompletion),
            PeriodCompletions = ReadList(reader, ReadCompletion),
            HomeroomNotices = new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadString()),
            HighestPopularityTier = ReadNullable(reader, ReadInt),
            MostPopularSeats = ReadList(reader, ReadSeat, ClassData.SeatCount),
            ChangedRelationships = ReadList(reader, ReadChangedRelationship, ClassData.SeatCount * ClassData.SeatCount)
        };
    }

    private static void WriteSocialActor(BinaryWriter writer, CampusSocialActorCheckpoint actor)
    {
        writer.Write(actor.Stamina);
        WriteNullable(writer, actor.StatusOverride, static (output, status) => output.Write((int)status));
        writer.Write(actor.InteractionLock);
        WriteNullable(writer, actor.RequestedIdlePose, static (output, pose) => output.Write((int)pose));
        WriteList(writer, actor.MoodSources, WriteMoodSource);
        WriteList(writer, actor.HistoryRuntime, WriteHistoryRuntime);
        WriteOptional(writer, actor.Baseline, CampusPlanningCheckpointFormat.WriteActorBaseline);
    }

    private static CampusSocialActorCheckpoint ReadSocialActor(BinaryReader reader)
    {
        return new(reader.ReadInt32(), ReadNullable(reader, ReadEnum<CampusAiState>), reader.ReadByte(), ReadNullable(reader, ReadIdlePosePhase))
        {
            MoodSources = ReadList(reader, ReadMoodSource),
            HistoryRuntime = ReadList(reader, ReadHistoryRuntime),
            Baseline = ReadOptional(reader, CampusPlanningCheckpointFormat.ReadActorBaseline)
        };
    }

    private static void WriteChangedRelationship(BinaryWriter writer, CampusChangedRelationship relationship)
    {
        writer.Write(relationship.Owner);
        writer.Write(relationship.Other);
    }

    private static CampusChangedRelationship ReadChangedRelationship(BinaryReader reader)
    {
        return new(ReadSeat(reader), ReadSeat(reader));
    }

    private static void WriteMoodSource(BinaryWriter writer, CampusMoodSourceCheckpoint source)
    {
        writer.Write(source.Axis);
        writer.Write(source.Seat);
    }

    private static CampusMoodSourceCheckpoint ReadMoodSource(BinaryReader reader)
    {
        return new(reader.ReadInt32(), ReadSeat(reader));
    }

    private static void WriteHistoryRuntime(BinaryWriter writer, CampusHistoryRuntimeCheckpoint history)
    {
        writer.Write(history.Kind);
        writer.Write(history.Index);
        writer.Write(history.RuntimeValue);
    }

    private static CampusHistoryRuntimeCheckpoint ReadHistoryRuntime(BinaryReader reader)
    {
        return new(reader.ReadByte(), ReadCount(reader), reader.ReadInt32());
    }

    private static void WriteSocialAction(BinaryWriter writer, CampusActionProgressCheckpoint progress)
    {
        writer.Write(progress.Initiator);
        writer.Write(progress.Recipient);
        writer.Write(progress.Action);
        writer.Write(progress.Counts.Total);
        writer.Write(progress.Counts.Acceptances);
        writer.Write(progress.Counts.Refusals);
        writer.Write(progress.Counts.Ignored);
    }

    private static CampusActionProgressCheckpoint ReadSocialAction(BinaryReader reader)
    {
        return new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), new(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32()));
    }

    private static void WriteCompletion(BinaryWriter writer, CampusCompletionCheckpoint completion)
    {
        writer.Write(completion.Seat);
        writer.Write(completion.Action);
    }

    private static CampusCompletionCheckpoint ReadCompletion(BinaryReader reader)
    {
        return new(ReadSeat(reader), reader.ReadInt32());
    }
}
