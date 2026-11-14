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
        ClassData data,
        int seat,
        Func<string, string, byte[]?> read)
    {
        if (data.NativeState is { } native && ReadRemovedRecords(native.Removed).TryGetValue(seat, out var record))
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

        var member = data.Roster[seat];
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
        ClassData data,
        int seat,
        int reason,
        Func<string, string, byte[]?> read)
    {
        var native = data.NativeState;
        if (native is null)
        {
            byte[] header = CreateHeader(data);
            var emptyRemoved = new byte[sizeof(int)];
            native = new NativeClassState(
                header,
                [],
                emptyRemoved,
                [],
                data.PlayerSeat);
        }
        var records = ReadRemovedRecords(native.Removed);
        // Native 494950 uses unique insertion: reusing a seat does not replace
        // its earlier removed record. Preserve those original bytes unchanged.
        if (!records.ContainsKey(seat))
        {
            var member = data.Roster[seat];
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(reason);
            global::System.IO.BinaryWriter receiverWriter = writer;
            byte computedValue = (byte)seat;
            receiverWriter.Write(computedValue);
            writer.Write(member.Club);
            global::System.IO.BinaryWriter computedWriter = writer;
            string computedValue2 = (uint)member.Club < data.Clubs.Count ? data.Clubs[member.Club].Name : data.Clubs[0].Name;
            WriteFixed(computedWriter, RemovedClubNameBytes, computedValue2);
            WriteFixed(writer, RemovedNameBytes, member.Family);
            WriteFixed(writer, RemovedNameBytes, member.Given);
            int personality = member.Personality;
            byte[] portrait = [];
            if (member.NativeCard is { } card)
            {
                int previewLength = RosterCard.PreviewLength(card);
                var fields = card.AsSpan(previewLength);
                personality = fields[RemovedCardPersonalityOffset];
                var portraitLengthField = fields[RemovedCardPortraitLengthOffset..];
                int length = BinaryPrimitives.ReadInt32LittleEndian(portraitLengthField);
                portrait = fields.Slice(RemovedCardPortraitOffset, length).ToArray();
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
            global::System.Collections.Generic.Dictionary<int, byte[]> receiverRecords = records;
            int computedKey = seat;
            byte[] computedValue3 = stream.ToArray();
            receiverRecords.Add(computedKey, computedValue3);
        }
        using var output = new MemoryStream();
        using var removedWriter = new BinaryWriter(output);
        removedWriter.Write(records.Count);
        foreach (var record in records.OrderBy(
            entry => entry.Key))
        {
            removedWriter.Write(record.Value);
        }

        return native with
        {
            Removed = output.ToArray(),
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
        var result = new Dictionary<int, byte[]>();
        for (int index = 0; index < count; index++)
        {
            int start = reader.Position;
            var fixedFields = reader.Take(RemovedFixedBytes);
            int seat = fixedFields[RemovedSeatOffset];
            if (seat >= Seats)
            {
                throw new InvalidDataException("Invalid removed character seat.");
            }

            int portraitBytes = reader.Count(bytes.Length);
            reader.Take(portraitBytes);
            byte[] removedRecord = reader.Slice(start);
            if (!result.TryAdd(seat, removedRecord))
            {
                throw new InvalidDataException("Duplicate removed character seat.");
            }
        }
        if (reader.Position != bytes.Length)
        {
            throw new InvalidDataException("Unexpected removed character data.");
        }

        return result;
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

    private static void WriteFixed(BinaryWriter writer, int length, string value)
    {
        var bytes = new byte[length];
        WriteText(bytes, value);
        writer.Write(bytes);
    }
}
