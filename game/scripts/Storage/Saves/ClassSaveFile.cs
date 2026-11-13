using System.Buffers.Binary;
using System.Globalization;
using System.Text;

internal sealed record NativeClassState(
    byte[] Header,
    Dictionary<int, NativeMemberState> Members,
    byte[] Removed,
    int[] FreeSeats,
    int PlayerSeat);

internal readonly record struct NativeStatusLayout(
    int ActionsStart,
    int ActionsEnd,
    int FixedStart,
    int HistoryStart,
    int HistoryTypes)
{
    internal static NativeStatusLayout Initial(int version)
    {
        return version == 100
        ? new(
            8,
            16,
            40,
            1884,
            75) : new(
                8,
                16,
                40,
                1888,
                81);
    }
}

internal sealed record NativeMemberState(
    RosterMember Member,
    byte[] Mood,
    Dictionary<int, byte[]> Relationships,
    byte[] Status,
    NativeStatusLayout StatusLayout,
    Dictionary<int, byte[]> Opinions,
    byte[] Lovers);

internal static partial class ClassSaveFile
{
    private const int CurrentVersion = 101;
    private const int Seats = ClassSaves.SeatCount;
    private const int OpinionBytes = 89;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932,
        EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)!;

    public static string Name(ClassData data)
    {
        return FormattableString.Invariant($"{data.University}学園{data.Year}年{data.ClassNumber}組");
    }

    public static ClassSave Read(ReadOnlySpan<byte> bytes, string id, long savedAt)
    {
        var reader = new SaveReader(bytes);
        int version = reader.Int32();
        if (version is not (100 or CurrentVersion))
        {
            throw new InvalidDataException($"Unsupported class save version {version}.");
        }

        string university = ReadText(reader.Take(64));
        int year = ReadNumber(reader.Take(16));
        int number = ReadNumber(reader.Take(16));
        int boys = reader.Count(Seats);
        int girls = reader.Count(Seats);
        if (boys + girls > Seats || university.Length == 0)
        {
            throw new InvalidDataException("Invalid class header.");
        }

        long hours = reader.UInt16();
        int minutes = reader.UInt16();
        int seconds = reader.UInt16();
        if (minutes > 59 || seconds > 59)
        {
            throw new InvalidDataException("Invalid class playtime.");
        }

        long playtime = (hours * 3600 + minutes * 60 + seconds) * 1000;
        var clubs = new Club[8];
        for (int i = 0; i < clubs.Length; i++)
        {
            string club = ReadText(reader.Take(24));
            int category = reader.Byte();
            if (category >= clubs.Length)
            {
                throw new InvalidDataException("Invalid club category.");
            }

            clubs[i] = new(club, category);
        }
        reader.Take(version == 100 ? 2 : 3);
        byte[] header = bytes[..reader.Position].ToArray();

        var roster = new Dictionary<int, RosterMember>();
        var members = new Dictionary<int, NativeMemberState>();
        for (int i = 0; i < boys + girls; i++)
        {
            int gender = reader.Byte();
            int seat = reader.Seat();
            var member = RosterCard.ReadNative(bytes[reader.Position..], "", out int size);
            reader.Take(size);
            if (member.Gender != gender || !roster.TryAdd(seat, member))
            {
                throw new InvalidDataException("Invalid or duplicate roster entry.");
            }

            members.Add(seat, ReadMemberState(ref reader, version, member));
        }
        if (roster.Values.Count(
            member => member.Gender == 0) != boys)
        {
            throw new InvalidDataException("Invalid class gender counts.");
        }

        int removedStart = reader.Position;
        int removedCount = reader.Count(Seats);
        for (int i = 0; i < removedCount; i++)
        {
            reader.Take(589);
            reader.Take(reader.Count(bytes.Length));
        }
        byte[] removed = reader.Slice(removedStart);
        var freeSeats = new int[reader.Count(Seats)];
        for (int i = 0; i < freeSeats.Length; i++)
        {
            freeSeats[i] = reader.Seat();
        }

        int player = reader.Seat();
        if (reader.Position != bytes.Length)
        {
            throw new InvalidDataException("Unexpected bytes at the end of the class save.");
        }

        return new(
            id,
            savedAt,
            playtime,
            new(
                university,
                year,
                number,
                clubs)
            {
                Roster = roster,
                NativeState = new(
                    header,
                    members,
                    removed,
                    freeSeats,
                    player),
                CycleDay = header[^2] is >= 1 and <= 42 ? header[^2] : 1,
                Weekday = header[^1] <= 6 ? (DayOfWeek)header[^1] : DayOfWeek.Sunday,
            });
    }

    private static NativeMemberState ReadMemberState(ref SaveReader reader, int version, RosterMember member)
    {
        int start = reader.Position;
        reader.SkipVector(4);
        reader.SkipVector(4);
        byte[] mood = reader.Slice(start);
        int count = reader.Count(Seats);
        var relationships = new Dictionary<int, byte[]>();
        for (int i = 0; i < count; i++)
        {
            start = reader.Position;
            int target = reader.Seat();
            reader.Take(16);
            reader.SkipVector(4);
            reader.Take(32);
            reader.SkipVector(4);
            reader.Take(4);
            if (!relationships.TryAdd(target, reader.Slice(start)))
            {
                throw new InvalidDataException("Duplicate class relationship.");
            }
        }

        start = reader.Position;
        reader.SkipVector(4);
        reader.SkipVector(4);
        int actionsStart = reader.Position - start;
        for (int i = 0; i < 2; i++)
        {
            int rows = reader.Count();
            for (int row = 0; row < rows; row++)
            {
                reader.Take(4);
                reader.SkipVector(20);
            }
        }
        int actionsEnd = reader.Position - start;
        for (int i = 0; i < 2; i++)
        {
            reader.SkipVector(12);
        }

        for (int i = 0; i < 4; i++)
        {
            reader.SkipVector(21);
        }

        int fixedStart = reader.Position - start;
        reader.Take(12 * 4 + 3 * 32 + 0x6a4);
        // Version 100 stores the 75 history lists directly. Version 101 prefixes the list count.
        int historyTypes = version == 100 ? 75 : reader.Count(256);
        int historyOffset = reader.Position - start;
        for (int i = 0; i < historyTypes; i++)
        {
            int rows = reader.Count();
            for (int row = 0; row < rows; row++)
            {
                reader.Take(6);
                reader.Take(reader.UInt16());
            }
        }
        byte[] status = reader.Slice(start);
        var opinions = new Dictionary<int, byte[]>();
        count = reader.Count(Seats);
        for (int i = 0; i < count; i++)
        {
            start = reader.Position;
            int target = reader.Seat();
            reader.Take(OpinionBytes - 4);
            if (!opinions.TryAdd(target, reader.Slice(start)))
            {
                throw new InvalidDataException("Duplicate class opinion.");
            }
        }
        if (reader.Count(Seats) != Seats)
        {
            throw new InvalidDataException("Invalid class lover table.");
        }

        return new(
            member,
            mood,
            relationships,
            status,
            new(
                actionsStart,
                actionsEnd,
                fixedStart,
                historyOffset,
                historyTypes),
            opinions,
            reader.Take(Seats * 5).ToArray());
    }

    public static byte[] Write(ClassData data, long playtimeMs, CampusSocialState? social = null)
    {
        var native = data.NativeState;
        byte[] header = native is null ? CreateHeader(data) : (byte[])native.Header.Clone();
        int version = BinaryPrimitives.ReadInt32LittleEndian(header);
        int boys = data.Roster.Values.Count(
            member => member.Gender == 0);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(100), boys);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(104), data.Roster.Count - boys);
        long seconds = Math.Clamp(playtimeMs, 0, 0xd65cb580L) / 1000;
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(108), (ushort)(seconds / 3600));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(110), (ushort)(seconds / 60 % 60));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(112), (ushort)(seconds % 60));
        header[^2] = (byte)data.CycleDay;
        header[^1] = (byte)data.Weekday;

        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        writer.Write(header);
        var retained = new Dictionary<int, NativeMemberState>();
        if (native is not null)
        {
            foreach (var (seat, original) in native.Members)
            {
                if (data.RetainsMember(seat, original))
                {
                    retained.Add(seat, original);
                }
            }
        }
        bool rosterChanged = native is null || retained.Count != data.Roster.Count || retained.Count != native.Members.Count;
        foreach (var (seat, member) in data.Roster)
        {
            writer.Write((byte)member.Gender);
            writer.Write(seat);
            RosterCard.WriteNative(writer, social?.WithUpdatedCard(seat, member) ?? member);
            retained.TryGetValue(seat, out var original);
            if (social?.WriteMood(writer, seat, original?.Mood) != true)
            {
                if (original is null)
                {
                    WriteInitialMood(writer);
                }
                else
                {
                    writer.Write(original.Mood);
                }
            }
            WriteRelationships(
                writer,
                seat,
                data,
                original,
                retained,
                rosterChanged,
                social);
            if (social?.WriteStatus(
                writer,
                seat,
                original,
                version) != true)
            {
                writer.Write(original?.Status ?? InitialStatus(version));
            }

            WriteOpinions(
                writer,
                seat,
                data,
                original,
                retained,
                rosterChanged,
                social);
            writer.Write(Seats);
            for (int target = 0; target < Seats; target++)
            {
                if (social?.WriteRomanceLover(writer, seat, target) == true)
                {
                    continue;
                }

                if (original is not null && (!rosterChanged || retained.ContainsKey(target)))
                {
                    writer.Write(original.Lovers.AsSpan(target * 5, 5));
                }
                else
                {
                    writer.Write((byte)0);
                    writer.Write(0);
                }
            }
        }
        if (native is null)
        {
            writer.Write(0);
        }
        else
        {
            writer.Write(native.Removed);
        }

        var freeSeats = native?.FreeSeats ?? [];
        if (native is not null && rosterChanged)
        {
            freeSeats = freeSeats.Concat(native.Members.Keys)
                .Where(
                    seat => !data.Roster.ContainsKey(seat))
                .Distinct()
                .ToArray();
        }

        writer.Write(freeSeats.Length);
        foreach (int seat in freeSeats)
        {
            writer.Write(seat);
        }

        writer.Write(data.PlayerSeat);

        return output.ToArray();
    }

    private static byte[] CreateHeader(ClassData data)
    {
        var header = new byte[317];
        BinaryPrimitives.WriteInt32LittleEndian(header, CurrentVersion);
        WriteText(header.AsSpan(4, 64), data.University);
        WriteText(header.AsSpan(68, 16), data.Year.ToString(CultureInfo.InvariantCulture));
        WriteText(header.AsSpan(84, 16), data.ClassNumber.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < data.Clubs.Count; i++)
        {
            int offset = 114 + i * 25;
            WriteText(header.AsSpan(offset, 24), data.Clubs[i].Name);
            header[offset + 24] = (byte)data.Clubs[i].Category;
        }
        header[314] = 1;

        return header;
    }

    private static void WriteInitialMood(BinaryWriter writer)
    {
        writer.Write(9);
        for (int i = 0; i < 9; i++)
        {
            writer.Write(i);
        }

        writer.Write(3);
        for (int i = 0; i < 3; i++)
        {
            writer.Write(8);
        }
    }

    internal static byte[] InitialStatus(int version)
    {
        var layout = NativeStatusLayout.Initial(version);
        var status = new byte[layout.HistoryStart + layout.HistoryTypes * 4];
        status.AsSpan(layout.FixedStart + 5 * 4, 5 * 4).Fill(0xff);
        if (version == CurrentVersion)
        {
            BinaryPrimitives.WriteInt32LittleEndian(status.AsSpan(layout.HistoryStart - 4), layout.HistoryTypes);
        }

        return status;
    }

    private static void WriteRelationships(
        BinaryWriter writer,
        int seat,
        ClassData data,
        NativeMemberState? original,
        Dictionary<int, NativeMemberState> retained,
        bool rosterChanged,
        CampusSocialState? social)
    {
        if (!rosterChanged && original is not null)
        {
            var added = data.Roster.Keys.Where(
                target => target != seat && !original.Relationships.ContainsKey(target) &&
                social?.HasRelationshipChanges(seat, target) == true).ToArray();
            writer.Write(original.Relationships.Count + added.Length);
            foreach (var (target, relationship) in original.Relationships)
            {
                if (social?.WriteRelationship(writer, seat, target) != true)
                {
                    writer.Write(relationship);
                }
            }

            foreach (int target in added)
            {
                social!.WriteRelationship(writer, seat, target);
            }

            return;
        }
        writer.Write(data.Roster.Count - 1);
        foreach (int target in data.Roster.Keys)
        {
            if (target == seat)
            {
                continue;
            }

            if (social?.WriteRelationship(writer, seat, target) == true)
            {
                continue;
            }

            if (original is not null && retained.ContainsKey(target) && original.Relationships.TryGetValue(target, out var relationship))
            {
                writer.Write(relationship);
            }
            else
            {
                writer.Write(target);
                writer.Write(new byte[9 * 4]);
                for (int axis = 0; axis < 4; axis++)
                {
                    writer.Write(2);
                }

                writer.Write(0);
                writer.Write(0);
            }
        }
    }

    private static void WriteOpinions(
        BinaryWriter writer,
        int seat,
        ClassData data,
        NativeMemberState? original,
        Dictionary<int, NativeMemberState> retained,
        bool rosterChanged,
        CampusSocialState? social)
    {
        if (!rosterChanged && original is not null)
        {
            var added = data.Roster.Keys.Where(
                target => target != seat && !original.Opinions.ContainsKey(target))
                .Select(
                    target => social?.UpdatedOpinion(seat, target))
                .OfType<byte[]>()
                .ToArray();
            writer.Write(original.Opinions.Count + added.Length);
            foreach (var (target, opinion) in original.Opinions)
            {
                writer.Write(social?.UpdatedOpinion(seat, target) ?? opinion);
            }

            foreach (var opinion in added)
            {
                writer.Write(opinion);
            }

            return;
        }
        writer.Write(data.Roster.Count - 1);
        foreach (int target in data.Roster.Keys)
        {
            if (target == seat)
            {
                continue;
            }

            if (social?.UpdatedOpinion(seat, target) is { } updated)
            {
                writer.Write(updated);
            }
            else if (original is not null && retained.ContainsKey(target) && original.Opinions.TryGetValue(target, out var opinion))
            {
                writer.Write(opinion);
            }
            else
            {
                writer.Write(InitialOpinion(target));
            }
        }
    }

    internal static byte[] InitialOpinion(int target)
    {
        var entry = new byte[OpinionBytes];
        BinaryPrimitives.WriteInt32LittleEndian(entry, target);
        entry[12] = 1;
        entry[13] = 1;
        entry[OpinionBytes - 4] = 2;

        return entry;
    }

    private static string ReadText(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);

        return ShiftJis.GetString(end < 0 ? bytes : bytes[..end]);
    }

    private static int ReadNumber(ReadOnlySpan<byte> bytes)
    {
        return int.TryParse(
            ReadText(bytes),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out int value) && value is >= 1 and <= 9
            ? value : throw new InvalidDataException("Invalid class year or number.");
    }

    private static void WriteText(Span<byte> bytes, string value)
    {
        int count = ShiftJis.GetByteCount(value);
        if (count >= bytes.Length)
        {
            throw new InvalidDataException("Class name or club name exceeds the original save format limit.");
        }

        ShiftJis.GetBytes(value.AsSpan(), bytes);
    }

    private ref struct SaveReader
    {
        private readonly ReadOnlySpan<byte> _bytes;

        public SaveReader(ReadOnlySpan<byte> bytes)
        {
            _bytes = bytes;
        }

        public int Position
        {
            get; private set;
        }

        public ReadOnlySpan<byte> Take(int size)
        {
            if (size < 0 || size > _bytes.Length - Position)
            {
                throw new InvalidDataException("Truncated class save.");
            }

            var result = _bytes.Slice(Position, size);
            Position += size;

            return result;
        }

        public byte[] Slice(int start)
        {
            return _bytes[start..Position].ToArray();
        }

        public byte Byte()
        {
            return Take(1)[0];
        }

        public int Int32()
        {
            return BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        }

        public ushort UInt16()
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        }

        public int Seat()
        {
            return Count(Seats - 1);
        }

        public int Count(int maximum = 65536)
        {
            int count = Int32();

            return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid class save count.");
        }

        public void SkipVector(int size)
        {
            Take(Count() * size);
        }
    }
}
