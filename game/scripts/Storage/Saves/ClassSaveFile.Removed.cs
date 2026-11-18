using System.Buffers.Binary;
using System.Globalization;
using System.Text;

internal sealed record NativeRemovedMemberIdentity(
    string Family,
    string Given,
    int Personality,
    string VoiceCode);

internal static partial class ClassSaveFile
{
    private const int RemovedFamilyOffset = 33;
    private const int RemovedGivenOffset = 49;
    private const int RemovedNameBytes = 16;
    private const int RemovedPersonalityOffset = 65;
    private const int RemovedVoiceCodeOffset = 69;
    private const int RemovedVoiceCodeBytes = 520;
    private const int RemovedFixedBytes = 589;
    private const int RemovedSeatOffset = 4;
    private const int RemovedClubNameBytes = 24;
    private const int MaximumVoiceCodeCharacters = 259;
    private const int RemovedCardPersonalityOffset = 0x41d;
    private const int RemovedCardPortraitLengthOffset = 0xbc3;
    private const int RemovedCardPortraitOffset = 0xbc7;

    internal static NativeRemovedMemberIdentity RemovalIdentity(
        ClassData classDetails,
        int seat,
        Func<string, string, byte[]?> read)
    {
        if (classDetails.NativeState is { } native && ReadRemovedRecords(native.Removed).TryGetValue(seat, out var record))
        {
            var familyBytes = record.AsSpan(RemovedFamilyOffset, RemovedNameBytes);
            string family = ReadText(familyBytes);
            var givenBytes = record.AsSpan(RemovedGivenOffset, RemovedNameBytes);
            string given = ReadText(givenBytes);
            var personalityBytes = record.AsSpan(RemovedPersonalityOffset);
            int personality = BinaryPrimitives.ReadInt32LittleEndian(personalityBytes);
            var encoding = Encoding.Unicode;
            var voiceCodeBytes = record.AsSpan(RemovedVoiceCodeOffset, RemovedVoiceCodeBytes);
            string voiceCode = encoding.GetString(voiceCodeBytes).Split('\0')[0];

            return new(
                family,
                given,
                personality,
                voiceCode);
        }

        var member = classDetails.Roster[seat];
        int currentPersonality = member.Personality;
        if (member.NativeCard is { } card)
        {
            int personalityIndex = RosterCard.PreviewLength(card) + RemovedCardPersonalityOffset;
            currentPersonality = card[personalityIndex];
        }

        string currentVoiceCode = PersonalityResource(
            currentPersonality,
            read);

        return new(
            member.Family,
            member.Given,
            currentPersonality,
            currentVoiceCode);
    }

    internal static NativeClassState RememberRemovedMember(
        ClassData classDetails,
        int seat,
        int reason,
        Func<string, string, byte[]?> read)
    {
        var native = classDetails.NativeState;
        if (native is null)
        {
            byte[] header = CreateHeader(classDetails);
            var emptyRemoved = new byte[sizeof(int)];
            native = new NativeClassState(
                header,
                [],
                emptyRemoved,
                [],
                classDetails.PlayerSeat);
        }
        var records = ReadRemovedRecords(native.Removed);
        // Native 494950 uses unique insertion: reusing a seat does not replace
        // its earlier removed record. Preserve those original bytes unchanged.
        if (!records.ContainsKey(seat))
        {
            var member = classDetails.Roster[seat];
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(reason);
            global::System.IO.BinaryWriter seatWriter = writer;
            byte seatByte = (byte)seat;
            seatWriter.Write(seatByte);
            writer.Write(member.Club);
            global::System.IO.BinaryWriter clubNameWriter = writer;
            string clubName = (uint)member.Club < classDetails.Clubs.Count ? classDetails.Clubs[member.Club].Name : classDetails.Clubs[0].Name;
            WriteFixed(clubNameWriter, RemovedClubNameBytes, clubName);
            WriteFixed(writer, RemovedNameBytes, member.Family);
            WriteFixed(writer, RemovedNameBytes, member.Given);
            int personality = member.Personality;
            byte[] portrait = [];
            if (member.NativeCard is { } card)
            {
                int previewLength = RosterCard.PreviewLength(card);
                var nativeCardFields = card.AsSpan(previewLength);
                personality = nativeCardFields[RemovedCardPersonalityOffset];
                var portraitLengthField = nativeCardFields[RemovedCardPortraitLengthOffset..];
                int portraitByteCount = BinaryPrimitives.ReadInt32LittleEndian(portraitLengthField);
                portrait = nativeCardFields.Slice(RemovedCardPortraitOffset, portraitByteCount).ToArray();
            }
            writer.Write(personality);
            // 535310(type0) returns resource identifier column1 (e.g. a00),
            // not translated display-name column2. 4BAAA0 stores260 UTF16 units.
            byte[] label = new byte[RemovedVoiceCodeBytes];
            string identifier = PersonalityResource(
                personality,
                read);
            var encoding = Encoding.Unicode;
            int characterCount = Math.Min(MaximumVoiceCodeCharacters, identifier.Length);
            var characters = identifier.AsSpan(0, characterCount);
            encoding.GetBytes(characters, label);
            writer.Write(label);
            writer.Write(portrait.Length);
            writer.Write(portrait);
            global::System.Collections.Generic.Dictionary<int, byte[]> removedRecordDestination = records;
            int removedSeat = seat;
            byte[] removedRecordBytes = stream.ToArray();
            removedRecordDestination.Add(removedSeat, removedRecordBytes);
        }
        using var removedTableStream = new MemoryStream();
        using var removedWriter = new BinaryWriter(removedTableStream);
        removedWriter.Write(records.Count);
        foreach (var record in records.OrderBy(
            entry => entry.Key))
        {
            removedWriter.Write(record.Value);
        }

        return native with
        {
            Removed = removedTableStream.ToArray(),
            FreeSeats = native.FreeSeats.Where(
                newcomer => newcomer != seat)
                .ToArray(),
        };
    }

    internal static string? RemovedMemberName(NativeClassState? native, int seat)
    {
        if (native is null || !ReadRemovedRecords(native.Removed).TryGetValue(seat, out var record))
        {
            return null;
        }

        // Serialized packed fields (4BAAA0), not their padded runtime offsets.
        var familyBytes = record.AsSpan(RemovedFamilyOffset, RemovedNameBytes);
        string family = ReadText(familyBytes);
        var givenBytes = record.AsSpan(RemovedGivenOffset, RemovedNameBytes);
        string given = ReadText(givenBytes);

        return (family + " " + given).Trim();
    }

    private static Dictionary<int, byte[]> ReadRemovedRecords(byte[] bytes)
    {
        var reader = new SaveReader(bytes);
        int count = reader.Count(Seats);
        var removedRecords = new Dictionary<int, byte[]>();
        for (int index = 0; index < count; index++)
        {
            int recordStartOffset = reader.Position;
            var fixedFields = reader.Take(RemovedFixedBytes);
            int seat = fixedFields[RemovedSeatOffset];
            if (seat >= Seats)
            {
                throw new InvalidDataException("Invalid removed character seat.");
            }

            int portraitBytes = reader.Count(bytes.Length);
            reader.Take(portraitBytes);
            byte[] removedRecord = reader.Slice(recordStartOffset);
            if (!removedRecords.TryAdd(seat, removedRecord))
            {
                throw new InvalidDataException("Duplicate removed character seat.");
            }
        }
        if (reader.Position != bytes.Length)
        {
            throw new InvalidDataException("Unexpected removed character data.");
        }

        return removedRecords;
    }

    private static string PersonalityResource(int personality, Func<string, string, byte[]?> read)
    {
        if (read("jg2e00_00_00", "jg2e_00_01_00_00.lst") is not { } table)
        {
            return "";
        }

        string text = ShiftJis.GetString(table);
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            var columns = line.Split('\t');
            if (columns.Length > 1 && int.TryParse(
                columns[0],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int id) && id == personality)
            {
                return columns[1];
            }
        }

        return "";
    }

    private static void WriteFixed(BinaryWriter writer, int fieldByteCount, string fieldText)
    {
        var bytes = new byte[fieldByteCount];
        WriteText(bytes, fieldText);
        writer.Write(bytes);
    }
}
