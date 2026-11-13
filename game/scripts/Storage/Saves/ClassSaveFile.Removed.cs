using System.Buffers.Binary;
using System.Globalization;
using System.Text;

internal static partial class ClassSaveFile
{
    internal static NativeClassState RememberRemovedMember(
        ClassData data,
        int seat,
        int reason,
        Func<string, string, byte[]?> read)
    {
        var native = data.NativeState ?? new NativeClassState(
            CreateHeader(data),
            [],
            new byte[4],
            [],
            data.PlayerSeat);
        var records = ReadRemovedRecords(native.Removed);
        // Native 494950 uses unique insertion: reusing a seat does not replace
        // its earlier removed record. Preserve those original bytes unchanged.
        if (!records.ContainsKey(seat))
        {
            var member = data.Roster[seat];
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(reason);
            writer.Write((byte)seat);
            writer.Write(member.Club);
            WriteFixed(writer, 24, (uint)member.Club < data.Clubs.Count ? data.Clubs[member.Club].Name : data.Clubs[0].Name);
            WriteFixed(writer, 16, member.Family);
            WriteFixed(writer, 16, member.Given);
            int personality = member.Personality;
            byte[] portrait = [];
            if (member.NativeCard is { } card)
            {
                var fields = card.AsSpan(RosterCard.PreviewLength(card));
                personality = fields[0x41d];
                int length = BinaryPrimitives.ReadInt32LittleEndian(fields[0xbc3..]);
                portrait = fields.Slice(0xbc7, length).ToArray();
            }
            writer.Write(personality);
            // 535310(type0) returns resource identifier column1 (e.g. a00),
            // not translated display-name column2. 4BAAA0 stores260 UTF16 units.
            byte[] label = new byte[520];
            string identifier = PersonalityResource(personality, read);
            Encoding.Unicode.GetBytes(identifier.AsSpan(0, Math.Min(259, identifier.Length)), label);
            writer.Write(label);
            writer.Write(portrait.Length);
            writer.Write(portrait);
            records.Add(seat, stream.ToArray());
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
            FreeSeats = native.FreeSeats.Append(seat)
                .Distinct()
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
        return (ReadText(record.AsSpan(33, 16)) + " " + ReadText(record.AsSpan(49, 16))).Trim();
    }

    private static Dictionary<int, byte[]> ReadRemovedRecords(byte[] bytes)
    {
        var reader = new SaveReader(bytes);
        int count = reader.Count(Seats);
        var result = new Dictionary<int, byte[]>();
        for (int index = 0; index < count; index++)
        {
            int start = reader.Position;
            var fixedFields = reader.Take(589);
            int seat = fixedFields[4];
            if (seat >= Seats)
            {
                throw new InvalidDataException("Invalid removed character seat.");
            }

            reader.Take(reader.Count(bytes.Length));
            if (!result.TryAdd(seat, reader.Slice(start)))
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

        using var reader = new StringReader(ShiftJis.GetString(table));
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
