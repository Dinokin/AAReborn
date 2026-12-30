using System.Buffers.Binary;
using AAReborn.Gameplay.Class;
using static AAReborn.Formats.Original.ClassSaves.NativeStatusLayout;

namespace AAReborn.Formats.Original.ClassSaves;

internal readonly record struct NativeStatusLayout(int ActionsStart, int FixedStart, int HistoryStart, int HistoryTypeCount)
{
    internal const int ActionVectorCount = 2;
    internal const int FixedStartOffset = 0x1dc;
    internal const int FixedEndOffset = 0x910;
    internal const int FixedBytes = FixedEndOffset - FixedStartOffset;
    internal const int AgreementVectorCount = 2;
    internal const int RoomRequestVectorCount = 4;
    internal const int LegacyHistoryTypeCount = 75;
    private const int CurrentHistoryTypeCount = 81;
    private const int InitialActionsStart = 2 * sizeof(int);
    private const int InitialFixedStart = InitialActionsStart + (ActionVectorCount + AgreementVectorCount + RoomRequestVectorCount) * sizeof(int);
    private const int InitialHistoryStart = InitialFixedStart + FixedBytes;
    private static readonly NativeStatusLayout LegacyInitial = new(InitialActionsStart, InitialFixedStart, InitialHistoryStart, LegacyHistoryTypeCount);
    private static readonly NativeStatusLayout CurrentInitial = new(InitialActionsStart, InitialFixedStart, InitialHistoryStart + sizeof(int), CurrentHistoryTypeCount);

    internal static NativeStatusLayout Initial(int version) => version == ClassSaveFile.LegacyVersion ? LegacyInitial : CurrentInitial;
}

internal record NativeMemberSections(byte[] Mood, Dictionary<int, byte[]> Relationships, byte[] Status, Dictionary<int, byte[]> Opinions, byte[] Lovers);
internal sealed record NativeMemberState(Guid CharacterId, byte[] Mood, Dictionary<int, byte[]> Relationships, byte[] Status, NativeStatusLayout StatusLayout, Dictionary<int, byte[]> Opinions, byte[] Lovers) : NativeMemberSections(Mood, Relationships, Status, Opinions, Lovers);

internal static partial class ClassSaveFile
{
    private const int RelationshipPrefixBytes = 16;
    private const int RelationshipFixedBytes = 32;
    internal const int RelationshipAxisCount = 4;
    private const int RelationshipLevelsOffset = sizeof(int) + RelationshipPrefixBytes + sizeof(int) + RelationshipFixedBytes / 2;
    internal const int InitialRelationshipLevel = 2;
    internal const int OpinionBytes = 89;
    private const int FirstInitialOpinionFlagOffset = 12;
    private const int SecondInitialOpinionFlagOffset = 13;
    private const int InitialOpinionLevel = 2;
    internal const int LoverRecordBytes = sizeof(byte) + sizeof(int);
    private const int InitialMoodCount = 9;
    private const int InitialMoodAxes = 3;
    private const int InitialMoodValue = 8;

    private const int ActionRecordBytes = 20;
    private const int AgreementRecordBytes = 12;
    private const int RoomRequestRecordBytes = 21;
    private const int MaximumHistoryTypeCount = 256;
    private const int HistoryRecordPrefixBytes = 6;
    private const int MissingStatusCount = 5;

    private static NativeMemberState ReadMemberState(ref SaveReader reader, int version, Guid characterId)
    {
        int start = reader.Position;
        reader.SkipVector(sizeof(int));
        reader.SkipVector(sizeof(int));
        byte[] mood = reader.Slice(start);

        int relationshipCount = reader.Count(Seats);
        var relationships = new Dictionary<int, byte[]>(relationshipCount);

        for (var index = 0; index < relationshipCount; index++)
        {
            start = reader.Position;
            int target = reader.Seat();
            reader.Take(RelationshipPrefixBytes);
            reader.SkipVector(sizeof(int));
            reader.Take(RelationshipFixedBytes);
            reader.SkipVector(sizeof(int));
            reader.Take(sizeof(int));

            if (!relationships.TryAdd(target, reader.Slice(start)))
                throw new InvalidDataException("Duplicate class relationship.");
        }

        start = reader.Position;
        NativeStatusLayout layout = ReadStatusLayout(ref reader, version);
        byte[] status = reader.Slice(start);

        int opinionCount = reader.Count(Seats);
        var opinions = new Dictionary<int, byte[]>(opinionCount);

        for (var index = 0; index < opinionCount; index++)
        {
            start = reader.Position;
            int target = reader.Seat();
            reader.Take(OpinionBytes - sizeof(int));

            if (!opinions.TryAdd(target, reader.Slice(start)))
                throw new InvalidDataException("Duplicate class opinion.");
        }

        if (reader.Count(Seats) != Seats)
            throw new InvalidDataException("Invalid class lover table.");

        return new NativeMemberState(characterId, mood, relationships, status, layout, opinions, reader.Take(Seats * LoverRecordBytes).ToArray());
    }

    private static NativeStatusLayout ReadStatusLayout(ref SaveReader reader, int version)
    {
        int start = reader.Position;
        reader.SkipVector(sizeof(int));
        reader.SkipVector(sizeof(int));
        int actionsStart = reader.Position - start;

        for (var direction = 0; direction < ActionVectorCount; direction++)
        {
            int targetCount = reader.Count();

            for (var index = 0; index < targetCount; index++)
            {
                reader.Take(sizeof(int));
                reader.SkipVector(ActionRecordBytes);
            }
        }

        for (var direction = 0; direction < AgreementVectorCount; direction++)
            reader.SkipVector(AgreementRecordBytes);

        for (var vector = 0; vector < RoomRequestVectorCount; vector++)
            reader.SkipVector(RoomRequestRecordBytes);

        int fixedStart = reader.Position - start;
        reader.Take(FixedBytes);
        // Version 100 stores the 75 history lists directly. Version 101 prefixes the list count.
        int historyCount = version == LegacyVersion ? LegacyHistoryTypeCount : reader.Count(MaximumHistoryTypeCount);
        int historyStart = reader.Position - start;

        for (var historyType = 0; historyType < historyCount; historyType++)
        {
            int entryCount = reader.Count();

            for (var index = 0; index < entryCount; index++)
            {
                reader.Take(HistoryRecordPrefixBytes);
                reader.Take(reader.UInt16());
            }
        }

        return new NativeStatusLayout(actionsStart, fixedStart, historyStart, historyCount);
    }

    private static NativeMemberState CreateMemberBasis(int seat, ClassData classDetails, Dictionary<int, NativeMemberState> retained, int version)
    {
        NativeMemberState? original = retained.GetValueOrDefault(seat);
        var relationships = new Dictionary<int, byte[]>();
        var opinions = new Dictionary<int, byte[]>();
        var lovers = new byte[Seats * LoverRecordBytes];

        foreach (int target in classDetails.Roster.Keys)
        {
            bool retainPair = original is not null && retained.ContainsKey(target);

            if (retainPair)
            {
                int loverOffset = target * LoverRecordBytes;
                original!.Lovers.AsSpan(loverOffset, LoverRecordBytes).CopyTo(lovers.AsSpan(loverOffset));
            }

            if (target == seat)
                continue;

            relationships.Add(target, (retainPair ? original!.Relationships.GetValueOrDefault(target) : null) ?? InitialRelationship(target));
            opinions.Add(target, (retainPair ? original!.Opinions.GetValueOrDefault(target) : null) ?? InitialOpinion(target));
        }

        if (original is not null)
            return original with
            {
                Relationships = relationships,
                Opinions = opinions,
                Lovers = lovers
            };

        NativeStatusLayout layout = Initial(version);

        return new NativeMemberState(classDetails.Roster[seat].CharacterId, InitialMood(), relationships, InitialStatus(version), layout, opinions, lovers);
    }

    private static byte[] InitialMood()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(InitialMoodCount);

        for (var index = 0; index < InitialMoodCount; index++)
            writer.Write(index);

        writer.Write(InitialMoodAxes);

        for (var index = 0; index < InitialMoodAxes; index++)
            writer.Write(InitialMoodValue);

        return stream.ToArray();
    }

    private static byte[] InitialStatus(int version)
    {
        NativeStatusLayout layout = Initial(version);
        var status = new byte[layout.HistoryStart + layout.HistoryTypeCount * sizeof(int)];
        const int missingStatusBytes = MissingStatusCount * sizeof(int);
        status.AsSpan(layout.FixedStart + missingStatusBytes, missingStatusBytes).Fill(byte.MaxValue);

        if (version == CurrentVersion)
            BinaryPrimitives.WriteInt32LittleEndian(status.AsSpan(layout.HistoryStart - sizeof(int)), layout.HistoryTypeCount);

        return status;
    }

    private static byte[] InitialRelationship(int target)
    {
        var relationship = new byte[sizeof(int) + RelationshipPrefixBytes + sizeof(int) + RelationshipFixedBytes + 2 * sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(relationship, target);

        for (var axis = 0; axis < RelationshipAxisCount; axis++)
            BinaryPrimitives.WriteInt32LittleEndian(relationship.AsSpan(RelationshipLevelsOffset + axis * sizeof(int)), InitialRelationshipLevel);

        return relationship;
    }

    internal static byte[] InitialOpinion(int target)
    {
        var opinion = new byte[OpinionBytes];
        BinaryPrimitives.WriteInt32LittleEndian(opinion, target);
        opinion[FirstInitialOpinionFlagOffset] = 1;
        opinion[SecondInitialOpinionFlagOffset] = 1;
        opinion[OpinionBytes - sizeof(int)] = InitialOpinionLevel;

        return opinion;
    }

    private static void WriteRecords(BinaryWriter writer, Dictionary<int, byte[]> records)
    {
        writer.Write(records.Count);

        foreach (byte[] record in records.Values)
            writer.Write(record);
    }
}