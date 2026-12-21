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

    private static Dictionary<int, Range> ReadRemovedRecords(ref SaveReader reader)
    {
        int sectionStart = reader.Position;
        int count = reader.Count(Seats);
        var records = new Dictionary<int, Range>(count);

        for (var index = 0; index < count; index++)
        {
            int start = reader.Position;
            ReadOnlySpan<byte> fields = reader.Take(RemovedFixedBytes);
            int seat = fields[RemovedSeatOffset];

            if (seat >= Seats)
                throw new InvalidDataException("Invalid removed character seat.");

            reader.Take(reader.Count(reader.Remaining));

            if (!records.TryAdd(seat, (start - sectionStart)..(reader.Position - sectionStart)))
                throw new InvalidDataException("Duplicate removed character seat.");
        }

        return records;
    }

    private static Dictionary<int, RemovedClassMember> DecodeRemovedMembers(Dictionary<int, Range> records, byte[] section)
    {
        var removed = new Dictionary<int, RemovedClassMember>();

        foreach ((int seat, Range range) in records)
        {
            Span<byte> record = section.AsSpan(range);

            var identity = new RemovedMemberIdentity(Guid.NewGuid(), ReadText(record.Slice(RemovedFamilyOffset, RemovedNameBytes)), ReadText(record.Slice(RemovedGivenOffset, RemovedNameBytes)))
            {
                Personality = BinaryPrimitives.ReadInt32LittleEndian(record.Slice(RemovedPersonalityOffset)),
                VoiceCode = BinaryFormat.ReadUnicodeName(record.Slice(RemovedVoiceCodeOffset, RemovedVoiceCodeBytes))
            };

            int reason = BinaryPrimitives.ReadInt32LittleEndian(record);
            int club = BinaryPrimitives.ReadInt32LittleEndian(record.Slice(RemovedClubOffset));
            string portrait = Convert.ToBase64String(record.Slice(RemovedFixedBytes + sizeof(int)));
            removed.Add(seat, new RemovedClassMember(identity, reason, club, portrait));
        }

        return removed;
    }

    private static void WriteRemovedMembers(BinaryWriter writer, ClassData classDetails)
    {
        NativeClassState? native = classDetails.NativeState;
        byte[] section = native?.Removed ?? new byte[sizeof(int)];
        var reader = new SaveReader(section);
        Dictionary<int, Range> stored = ReadRemovedRecords(ref reader);
        Dictionary<int, byte[]>? added = null;

        foreach ((int seat, RemovedClassMember removed) in classDetails.RemovedMembers)
        {
            // Native removal keeps the first record when a removed seat is reused.
            if (stored.ContainsKey(seat))
                continue;

            added ??= [];
            added.Add(seat, EncodeRemovedMember(seat, removed, classDetails.Clubs[removed.Club].Name));
        }

        if (added is null)
        {
            writer.Write(section);

            return;
        }

        writer.Write(stored.Count + added.Count);

        foreach (int seat in stored.Keys.Concat(added.Keys).Order())
        {
            if (stored.TryGetValue(seat, out Range range))
                writer.Write(section.AsSpan(range));
            else
                writer.Write(added[seat]);
        }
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
        Encoding.Unicode.GetEncoder().Convert(removed.Identity.VoiceCode, encodedVoice[..^sizeof(char)], true, out _, out _, out _);
        writer.Write(encodedVoice);
        byte[] portrait = Convert.FromBase64String(removed.Portrait);
        writer.Write(portrait.Length);
        writer.Write(portrait);

        return stream.ToArray();
    }

    private static void WriteRemovedName(BinaryWriter writer, string name, Span<byte> bytes)
    {
        bytes.Clear();
        ShiftJis.GetEncoder().Convert(name, bytes[..^sizeof(byte)], true, out _, out _, out _);
        writer.Write(bytes);
    }
}