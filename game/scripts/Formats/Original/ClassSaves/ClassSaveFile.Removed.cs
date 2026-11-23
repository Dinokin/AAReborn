using System.Buffers.Binary;
using System.Text;
using AAReborn.Gameplay.Class;

namespace AAReborn.Formats.Original.ClassSaves;

internal static partial class ClassSaveFile
{
    private const int RemovedSeatOffset = sizeof(int);
    private const int RemovedClubOffset = RemovedSeatOffset + sizeof(byte);
    private const int RemovedClubNameBytes = 24;
    private const int RemovedFamilyOffset = RemovedClubOffset + sizeof(int) + RemovedClubNameBytes;
    private const int RemovedNameBytes = 16;
    private const int RemovedGivenOffset = RemovedFamilyOffset + RemovedNameBytes;
    private const int RemovedPersonalityOffset = RemovedGivenOffset + RemovedNameBytes;
    private const int RemovedVoiceCodeOffset = RemovedPersonalityOffset + sizeof(int);
    private const int RemovedVoiceCodeBytes = 520;
    private const int RemovedFixedBytes = RemovedVoiceCodeOffset + RemovedVoiceCodeBytes;

    private static Dictionary<int, byte[]> ReadRemovedRecords(ref SaveReader reader)
    {
        int count = reader.Count(Seats);
        var records = new Dictionary<int, byte[]>();
        for (int index = 0; index < count; index++)
        {
            int start = reader.Position;
            var fields = reader.Take(RemovedFixedBytes);
            int seat = fields[RemovedSeatOffset];
            if (seat >= Seats)
                throw new InvalidDataException("Invalid removed character seat.");

            reader.Take(reader.Count(reader.Remaining));
            if (!records.TryAdd(seat, reader.Slice(start)))
                throw new InvalidDataException("Duplicate removed character seat.");
        }

        return records;
    }

    private static Dictionary<int, RemovedClassMember> DecodeRemovedMembers(Dictionary<int, byte[]> records)
    {
        var removed = new Dictionary<int, RemovedClassMember>();
        foreach (var (seat, record) in records)
        {
            var identity = new RemovedMemberIdentity(Guid.NewGuid(), ReadText(record.AsSpan(RemovedFamilyOffset, RemovedNameBytes)), ReadText(record.AsSpan(RemovedGivenOffset, RemovedNameBytes)))
            {
                Personality = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(RemovedPersonalityOffset)),
                VoiceCode = Encoding.Unicode.GetString(record.AsSpan(RemovedVoiceCodeOffset, RemovedVoiceCodeBytes)).Split('\0')[0]
            };
            int reason = BinaryPrimitives.ReadInt32LittleEndian(record);
            int club = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(RemovedClubOffset));
            string portrait = Convert.ToBase64String(record.AsSpan(RemovedFixedBytes + sizeof(int)));
            removed.Add(seat, new(identity, reason, club, portrait));
        }

        return removed;
    }

    private static void WriteRemovedMembers(BinaryWriter writer, ClassData classDetails)
    {
        var native = classDetails.NativeState;
        var reader = new SaveReader(native?.Removed ?? new byte[sizeof(int)]);
        var records = ReadRemovedRecords(ref reader);
        int importedCount = records.Count;
        foreach (var (seat, removed) in classDetails.RemovedMembers)
        {
            // Native removal keeps the first record when a removed seat is reused.
            if (!records.ContainsKey(seat))
                records.Add(seat, EncodeRemovedMember(seat, removed, classDetails.Clubs[removed.Club].Name));
        }

        if (native is not null && records.Count == importedCount)
        {
            writer.Write(native.Removed);

            return;
        }

        writer.Write(records.Count);
        foreach (var record in records.OrderBy(entry => entry.Key))
            writer.Write(record.Value);
    }

    private static byte[] EncodeRemovedMember(int seat, RemovedClassMember removed, string clubName)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(removed.Reason);
        writer.Write((byte)seat);
        writer.Write(removed.Club);

        Span<byte> encodedClub = stackalloc byte[RemovedClubNameBytes];
        WriteRemovedName(writer, clubName, encodedClub);
        Span<byte> encodedName = stackalloc byte[RemovedNameBytes];
        WriteRemovedName(writer, removed.Identity.Family, encodedName);
        WriteRemovedName(writer, removed.Identity.Given, encodedName);
        writer.Write(removed.Identity.Personality);

        Span<byte> encodedVoice = stackalloc byte[RemovedVoiceCodeBytes];
        encodedVoice.Clear();
        Encoding.Unicode.GetEncoder().Convert(removed.Identity.VoiceCode, encodedVoice[..^sizeof(char)], flush: true, out _, out _, out _);
        writer.Write(encodedVoice);
        byte[] portrait = Convert.FromBase64String(removed.Portrait);
        writer.Write(portrait.Length);
        writer.Write(portrait);

        return stream.ToArray();
    }

    private static void WriteRemovedName(BinaryWriter writer, string name, Span<byte> bytes)
    {
        bytes.Clear();
        ShiftJis.GetEncoder().Convert(name, bytes[..^sizeof(byte)], flush: true, out _, out _, out _);
        writer.Write(bytes);
    }
}
