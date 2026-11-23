using System.Buffers.Binary;
using AAReborn.Gameplay.Class;

namespace AAReborn.Formats.Original.ClassSaves;

internal static partial class NativeClassProgress
{
    private const int RelationshipAxisCount = 4;
    private const int NeutralRelationshipLevel = 2;
    private const int LoverRecordSize = sizeof(byte) + sizeof(int);

    internal static ClassProgress Read(ClassData classDetails, NativeClassState native)
    {
        var rosterSeats = new Dictionary<int, Guid>();
        var members = new Dictionary<Guid, MemberProgress>();
        foreach (var (seat, member) in classDetails.Roster)
            rosterSeats.Add(seat, member.CharacterId);

        foreach (var (seat, original) in native.Members)
            members.Add(rosterSeats[seat], ReadMember(seat, rosterSeats, original));

        return new(ClassSaveFile.HasInitialDay(native), native.FreeSeats, members, rosterSeats);
    }

    internal static NativeMemberState Capture(int seat, ClassData classDetails, NativeMemberState basis, int version)
    {
        if (classDetails.ProgressForSeat(seat) is not { } progress)
            return basis;

        var relationships = new Dictionary<int, byte[]>(basis.Relationships);
        var opinions = new Dictionary<int, byte[]>(basis.Opinions);
        var lovers = (byte[])basis.Lovers.Clone();
        foreach (var (target, member) in classDetails.Roster)
        {
            if (target == seat)
                continue;

            if (progress.Relationships.TryGetValue(member.CharacterId, out var relationship) &&
                (relationships.ContainsKey(target) || !IsNeutral(relationship)))
                relationships[target] = WriteRelationship(target, relationship);

            if (progress.Opinions.TryGetValue(member.CharacterId, out var opinion))
                WriteOpinion(opinions, target, opinion);

            var lover = lovers.AsSpan(target * LoverRecordSize, LoverRecordSize);
            if (progress.Lovers.TryGetValue(member.CharacterId, out var saved))
            {
                lover[0] = saved.Flag;
                BinaryPrimitives.WriteInt32LittleEndian(lover[1..], saved.DayWord);
            }
            else
            {
                lover.Clear();
            }
        }

        using var moodStream = new MemoryStream();
        using var moodWriter = new BinaryWriter(moodStream);
        WriteVector(moodWriter, progress.Mood.Current);
        WriteVector(moodWriter, progress.Mood.Baseline);
        var status = WriteStatus(basis, progress.Memory, version);

        return basis with
        {
            Mood = moodStream.ToArray(),
            Relationships = relationships,
            Status = status.Bytes,
            StatusLayout = status.Layout,
            Opinions = opinions,
            Lovers = lovers
        };
    }

    private static MemberProgress ReadMember(int seat, Dictionary<int, Guid> rosterSeats, NativeMemberState original)
    {
        using var moodReader = new BinaryReader(new MemoryStream(original.Mood, writable: false));
        var mood = new MoodProgress(ReadVector(moodReader), ReadVector(moodReader));
        var relationships = new Dictionary<Guid, RelationProgress>();
        var opinions = new Dictionary<Guid, OpinionProgress>();
        var lovers = new Dictionary<Guid, LoverProgress>();
        foreach (var (target, identity) in rosterSeats)
        {
            if (target == seat)
                continue;

            if (original.Relationships.TryGetValue(target, out var relationship))
                relationships.Add(identity, ReadRelationship(relationship));

            if (original.Opinions.TryGetValue(target, out var opinion))
                opinions.Add(identity, ReadOpinion(opinion));

            var lover = original.Lovers.AsSpan(target * LoverRecordSize, LoverRecordSize);
            int dayWord = BinaryPrimitives.ReadInt32LittleEndian(lover[1..]);
            if (lover[0] != 0 || dayWord != 0)
                lovers.Add(identity, new(lover[0], dayWord));
        }

        return new(mood, ReadStatus(original))
        {
            Relationships = relationships,
            Opinions = opinions,
            Lovers = lovers
        };
    }

    private static RelationProgress ReadRelationship(byte[] relationship)
    {
        using var reader = new BinaryReader(new MemoryStream(relationship, writable: false));
        reader.ReadInt32();
        var pending = ReadWords(reader, RelationshipAxisCount);
        var tokens = ReadVector(reader);
        var counts = ReadWords(reader, RelationshipAxisCount);
        var levels = ReadWords(reader, RelationshipAxisCount);

        return new(pending, tokens, counts, levels)
        {
            TiedAxes = ReadVector(reader),
            MaxCount = reader.ReadInt32()
        };
    }

    private static byte[] WriteRelationship(int seat, RelationProgress relationship)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(seat);
        WriteWords(writer, relationship.PendingPoints);
        WriteVector(writer, relationship.Tokens);
        WriteWords(writer, relationship.Counts);
        WriteWords(writer, relationship.Levels);
        WriteVector(writer, relationship.TiedAxes);
        writer.Write(relationship.MaxCount);

        return stream.ToArray();
    }

    private static bool IsNeutral(RelationProgress relationship)
    {
        return relationship.Tokens.Length == 0 && relationship.TiedAxes.Length == 0 && relationship.MaxCount == 0 &&
            relationship.PendingPoints.All(points => points == 0) && relationship.Counts.All(count => count == 0) &&
            relationship.Levels.All(level => level == NeutralRelationshipLevel);
    }

    private const int OpinionTimerOffset = ClassSaveFile.OpinionBytes - sizeof(int);
    private const int FirstOpinionFlagOffset = sizeof(int);
    private const int OmittedOpinionId = 0x4f;

    private static OpinionProgress ReadOpinion(ReadOnlySpan<byte> record)
    {
        var flags = new Dictionary<int, byte>();
        for (int offset = FirstOpinionFlagOffset; offset < OpinionTimerOffset; offset++)
            if (record[offset] != 0)
                flags.Add(OpinionId(offset), record[offset]);

        return new(flags) { ConcernDays = BinaryPrimitives.ReadInt32LittleEndian(record[OpinionTimerOffset..]) };
    }

    private static void WriteOpinion(Dictionary<int, byte[]> opinions, int target, OpinionProgress opinion)
    {
        var record = new byte[ClassSaveFile.OpinionBytes];
        BinaryPrimitives.WriteInt32LittleEndian(record, target);
        for (int offset = FirstOpinionFlagOffset; offset < OpinionTimerOffset; offset++)
            record[offset] = opinion.Flag(OpinionId(offset));

        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(OpinionTimerOffset), opinion.ConcernDays);

        if (opinions.ContainsKey(target) || !record.AsSpan().SequenceEqual(ClassSaveFile.InitialOpinion(target)))
            opinions[target] = record;
    }

    private static int OpinionId(int offset)
    {
        return offset < OmittedOpinionId ? offset : offset + 1;
    }

    private static int[] ReadVector(BinaryReader reader)
    {
        return ReadWords(reader, reader.ReadInt32());
    }

    private static int[] ReadWords(BinaryReader reader, int count)
    {
        var words = new int[count];
        for (int index = 0; index < words.Length; index++)
            words[index] = reader.ReadInt32();

        return words;
    }

    private static void WriteVector(BinaryWriter writer, int[] words)
    {
        writer.Write(words.Length);
        WriteWords(writer, words);
    }

    private static void WriteWords(BinaryWriter writer, int[] words)
    {
        foreach (int word in words)
            writer.Write(word);
    }
}
