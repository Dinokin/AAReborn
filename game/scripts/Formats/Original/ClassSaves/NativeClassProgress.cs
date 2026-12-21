using System.Buffers.Binary;
using AAReborn.Characters;
using AAReborn.Gameplay.Class;

namespace AAReborn.Formats.Original.ClassSaves;

internal static partial class NativeClassProgress
{
    private const int RelationshipAxisCount = 4;
    private const int NeutralRelationshipLevel = 2;
    private const int LoverRecordSize = sizeof(byte) + sizeof(int);

    private const int OpinionTimerOffset = ClassSaveFile.OpinionBytes - sizeof(int);
    private const int FirstOpinionFlagOffset = sizeof(int);
    private const int OmittedOpinionId = 0x4f;
    private static readonly byte[] InitialOpinion = ClassSaveFile.InitialOpinion(0);

    internal static ClassProgress Read(ClassData classDetails, NativeClassState native)
    {
        var rosterSeats = new Dictionary<int, Guid>();
        var members = new Dictionary<Guid, MemberProgress>();

        foreach ((int seat, RosterMember member) in classDetails.Roster)
            rosterSeats.Add(seat, member.CharacterId);

        foreach ((int seat, NativeMemberState original) in native.Members)
            members.Add(rosterSeats[seat], ReadMember(seat, rosterSeats, original));

        return new ClassProgress(ClassSaveFile.HasInitialDay(native), native.FreeSeats, members, rosterSeats);
    }

    internal static NativeMemberSections Capture(int seat, ClassData classDetails, NativeMemberState basis, int version)
    {
        if (classDetails.ProgressForSeat(seat) is not { } progress)
            return basis;

        var relationships = new Dictionary<int, byte[]>(basis.Relationships);
        var opinions = new Dictionary<int, byte[]>(basis.Opinions);
        var lovers = (byte[])basis.Lovers.Clone();

        foreach ((int target, RosterMember member) in classDetails.Roster)
        {
            if (target == seat)
                continue;

            if (progress.Relationships.TryGetValue(member.CharacterId, out RelationProgress? relationship) && (relationships.ContainsKey(target) || !IsNeutral(relationship)))
                relationships[target] = WriteRelationship(target, relationship);

            if (progress.Opinions.TryGetValue(member.CharacterId, out OpinionProgress? opinion))
                WriteOpinion(opinions, target, opinion);

            Span<byte> lover = lovers.AsSpan(target * LoverRecordSize, LoverRecordSize);

            if (progress.Lovers.TryGetValue(member.CharacterId, out LoverProgress saved))
            {
                lover[0] = saved.Flag;
                BinaryPrimitives.WriteInt32LittleEndian(lover[1..], saved.DayWord);
            }
            else
            {
                lover.Clear();
            }
        }

        using var moodStream = new MemoryStream(checked((progress.Mood.Current.Length + progress.Mood.Baseline.Length + 2) * sizeof(int)));
        using var moodWriter = new BinaryWriter(moodStream);
        WriteVector(moodWriter, progress.Mood.Current);
        WriteVector(moodWriter, progress.Mood.Baseline);

        return new NativeMemberSections(moodStream.GetBuffer(), relationships, WriteStatus(basis, progress.Memory, version), opinions, lovers);
    }

    private static MemberProgress ReadMember(int seat, Dictionary<int, Guid> rosterSeats, NativeMemberState original)
    {
        using var moodReader = new BinaryReader(new MemoryStream(original.Mood, false));
        var mood = new MoodProgress(ReadVector(moodReader), ReadVector(moodReader));
        var relationships = new Dictionary<Guid, RelationProgress>(original.Relationships.Count);
        var opinions = new Dictionary<Guid, OpinionProgress>(original.Opinions.Count);
        var lovers = new Dictionary<Guid, LoverProgress>();

        foreach ((int target, Guid identity) in rosterSeats)
        {
            if (target == seat)
                continue;

            if (original.Relationships.TryGetValue(target, out byte[]? relationship))
                relationships.Add(identity, ReadRelationship(relationship));

            if (original.Opinions.TryGetValue(target, out byte[]? opinion))
                opinions.Add(identity, ReadOpinion(opinion));

            Span<byte> lover = original.Lovers.AsSpan(target * LoverRecordSize, LoverRecordSize);
            int dayWord = BinaryPrimitives.ReadInt32LittleEndian(lover[1..]);

            if (lover[0] != 0 || dayWord != 0)
                lovers.Add(identity, new LoverProgress(lover[0], dayWord));
        }

        return new MemberProgress(mood, ReadStatus(original))
        {
            Relationships = relationships,
            Opinions = opinions,
            Lovers = lovers
        };
    }

    private static RelationProgress ReadRelationship(byte[] relationship)
    {
        using var reader = new BinaryReader(new MemoryStream(relationship, false));
        reader.ReadInt32();
        int[] pending = ReadWords(reader, RelationshipAxisCount);
        int[] tokens = ReadVector(reader);
        int[] counts = ReadWords(reader, RelationshipAxisCount);
        int[] levels = ReadWords(reader, RelationshipAxisCount);

        return new RelationProgress(pending, tokens, counts, levels)
        {
            TiedAxes = ReadVector(reader),
            MaxCount = reader.ReadInt32()
        };
    }

    private static byte[] WriteRelationship(int seat, RelationProgress relationship)
    {
        const int fixedWords = 4;
        int wordCount = checked(fixedWords + relationship.PendingPoints.Length + relationship.Tokens.Length + relationship.Counts.Length + relationship.Levels.Length + relationship.TiedAxes.Length);
        using var stream = new MemoryStream(checked(wordCount * sizeof(int)));
        using var writer = new BinaryWriter(stream);
        writer.Write(seat);
        WriteWords(writer, relationship.PendingPoints);
        WriteVector(writer, relationship.Tokens);
        WriteWords(writer, relationship.Counts);
        WriteWords(writer, relationship.Levels);
        WriteVector(writer, relationship.TiedAxes);
        writer.Write(relationship.MaxCount);

        return stream.GetBuffer();
    }

    private static bool IsNeutral(RelationProgress relationship)
    {
        return relationship.Tokens.Length == 0 && relationship.TiedAxes.Length == 0 && relationship.MaxCount == 0 && relationship.PendingPoints.All(points => points == 0) && relationship.Counts.All(count => count == 0) && relationship.Levels.All(level => level == NeutralRelationshipLevel);
    }

    private static OpinionProgress ReadOpinion(ReadOnlySpan<byte> record)
    {
        var flags = new Dictionary<int, byte>();

        for (int offset = FirstOpinionFlagOffset; offset < OpinionTimerOffset; offset++)
        {
            if (record[offset] != 0)
                flags.Add(OpinionId(offset), record[offset]);
        }

        return new OpinionProgress(flags)
        {
            ConcernDays = BinaryPrimitives.ReadInt32LittleEndian(record[OpinionTimerOffset..])
        };
    }

    private static void WriteOpinion(Dictionary<int, byte[]> opinions, int target, OpinionProgress opinion)
    {
        var record = new byte[ClassSaveFile.OpinionBytes];
        BinaryPrimitives.WriteInt32LittleEndian(record, target);

        for (int offset = FirstOpinionFlagOffset; offset < OpinionTimerOffset; offset++)
            record[offset] = opinion.Flag(OpinionId(offset));

        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(OpinionTimerOffset), opinion.ConcernDays);

        if (opinions.ContainsKey(target) || !record.AsSpan(FirstOpinionFlagOffset).SequenceEqual(InitialOpinion.AsSpan(FirstOpinionFlagOffset)))
            opinions[target] = record;
    }

    private static int OpinionId(int offset) => offset < OmittedOpinionId ? offset : offset + 1;

    private static int[] ReadVector(BinaryReader reader) => ReadWords(reader, reader.ReadInt32());

    private static int[] ReadWords(BinaryReader reader, int count)
    {
        var words = new int[count];

        for (var index = 0; index < words.Length; index++)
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