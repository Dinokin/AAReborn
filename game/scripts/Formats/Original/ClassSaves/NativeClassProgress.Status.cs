using System.Buffers.Binary;
using System.Text;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Formats.Original.ClassSaves;

internal static partial class NativeClassProgress
{
    private const int FixedStartOffset = 0x1dc;
    private const int FirstAssessmentOffset = 0x1f0;
    private const int FirstEncounterTotalOffset = 0x204;
    private const int PartnerNamesOffset = 0x20c;
    private const int ActivityOffset = 0x26c;
    private const int FirstPairCounterOffset = 0x334;
    private const int FixedEndOffset = 0x910;
    private const int FixedStatusBytes = FixedEndOffset - FixedStartOffset;
    private const int ActivityWordCount = (FirstPairCounterOffset - ActivityOffset) / sizeof(int);
    private const int AgreementVectorCount = 2;
    private const int RequestVectorCount = 4;
    private const int PartnerNameSize = 32;
    private const int PartnerNameCount = 3;
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding PartnerEncoding = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    private static MemoryProgress ReadStatus(NativeMemberState member)
    {
        using var reader = new BinaryReader(new MemoryStream(member.Status, writable: false));
        int[] outgoingDates = ReadVector(reader);
        int[] incomingDates = ReadVector(reader);
        var receivedActions = ReadActions(reader);
        var sentActions = ReadActions(reader);
        var agreements = new AgreementProgress[AgreementVectorCount][];
        for (int index = 0; index < agreements.Length; index++)
            agreements[index] = ReadVector(reader, ReadAgreement);

        var requests = new RoomRequestProgress[RequestVectorCount][];
        for (int index = 0; index < requests.Length; index++)
            requests[index] = ReadVector(reader, ReadRequest);

        var fixedFields = member.Status.AsSpan(member.StatusLayout.FixedStart, FixedStatusBytes);
        var partnerNames = new string?[PartnerNameCount];
        for (int index = 0; index < partnerNames.Length; index++)
            partnerNames[index] = ReadPartnerName(fixedFields.Slice(PartnerNamesOffset - FixedStartOffset + index * PartnerNameSize, PartnerNameSize));

        reader.BaseStream.Position = member.StatusLayout.FixedStart;
        var fixedCounters = new FixedStatusCounters
        {
            FightVictories = reader.ReadInt32(),
            ClassesSkipped = reader.ReadInt32(),
            WinsOverOthers = reader.ReadInt32(),
            PartnerCount = reader.ReadInt32(),
            Rejections = reader.ReadInt32()
        };
        reader.BaseStream.Position = member.StatusLayout.FixedStart + ActivityOffset - FixedStartOffset;
        int[] activity = ReadWords(reader, ActivityWordCount);
        reader.BaseStream.Position = member.StatusLayout.HistoryStart;
        var history = new Dictionary<int, HistoryProgress[]>();
        for (int type = 0; type < member.StatusLayout.HistoryTypeCount; type++)
        {
            var entries = ReadVector(reader, ReadHistory);
            if (entries.Length != 0)
                history.Add(type, entries);
        }

        return new()
        {
            OutgoingDates = outgoingDates,
            IncomingDates = incomingDates,
            ReceivedActions = receivedActions,
            SentActions = sentActions,
            Agreements = agreements,
            RoomRequests = requests,
            FixedCounters = fixedCounters,
            ActivityWords = activity,
            EncounterCounters = ReadEncounterCounters(fixedFields),
            EncounterPartners = partnerNames,
            History = history
        };
    }

    private static byte[] WriteStatus(NativeMemberState basis, MemoryProgress memory, int version)
    {
        using var source = new BinaryReader(new MemoryStream(basis.Status, writable: false));
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        WriteVector(writer, memory.OutgoingDates);
        WriteVector(writer, memory.IncomingDates);

        source.BaseStream.Position = basis.StatusLayout.ActionsStart;
        WriteActions(writer, source, basis.Status, memory.ReceivedActions);
        WriteActions(writer, source, basis.Status, memory.SentActions);

        foreach (var agreements in memory.Agreements)
        {
            writer.Write(agreements.Length);
            foreach (var agreement in agreements)
            {
                writer.Write(agreement.CounterpartSeat);
                writer.Write(agreement.AssessmentKind);
                writer.Write(agreement.EarnedFlag);
            }
        }

        foreach (var requests in memory.RoomRequests)
        {
            writer.Write(requests.Length);
            foreach (var request in requests)
            {
                writer.Write(request.FulfillmentState);
                writer.Write(request.CounterpartSeat);
                writer.Write(request.AboutSeat);
                writer.Write(request.ActionGroupIndex);
                writer.Write(request.MeetingRoom);
                writer.Write((int)request.Action);
            }
        }

        int fixedStart = (int)stream.Position;
        writer.Write(basis.Status.AsSpan(basis.StatusLayout.FixedStart, FixedStatusBytes));
        WriteFixedFields(stream.GetBuffer().AsSpan(fixedStart, FixedStatusBytes), memory);

        int historyTypeCount = basis.StatusLayout.HistoryTypeCount;
        if (version != ClassSaveFile.LegacyVersion)
        {
            if (basis.StatusLayout.HistoryStart == basis.StatusLayout.FixedStart + FixedStatusBytes)
                historyTypeCount = NativeStatusLayout.Initial(version).HistoryTypeCount;

            foreach (var (type, entries) in memory.History)
            {
                if (entries.Length != 0 && type >= historyTypeCount)
                    historyTypeCount = type + 1;
            }

            writer.Write(historyTypeCount);
        }

        for (int type = 0; type < historyTypeCount; type++)
        {
            var entries = memory.History.GetValueOrDefault(type) ?? [];
            WriteHistory(writer, type, entries);
        }

        return stream.ToArray();
    }

    private static ActionProgress[] ReadActions(BinaryReader reader)
    {
        var actions = new List<ActionProgress>();
        int targets = reader.ReadInt32();
        for (int index = 0; index < targets; index++)
        {
            int seat = reader.ReadInt32();
            int count = reader.ReadInt32();
            for (int actionIndex = 0; actionIndex < count; actionIndex++)
            {
                var action = (CampusAction)reader.ReadInt32();
                var statistics = new CampusActionRecord(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32());
                actions.Add(new(seat, action, statistics));
            }
        }

        return actions.ToArray();
    }

    private static void WriteActions(BinaryWriter writer, BinaryReader source, byte[] nativeStatus, ActionProgress[] actions)
    {
        int start = (int)source.BaseStream.Position;
        int targets = source.ReadInt32();
        int actionIndex = 0;
        bool matches = true;
        for (int target = 0; target < targets; target++)
        {
            int seat = source.ReadInt32();
            int count = source.ReadInt32();
            for (int index = 0; index < count; index++, actionIndex++)
            {
                var action = (CampusAction)source.ReadInt32();
                var statistics = new CampusActionRecord(source.ReadUInt32(), source.ReadUInt32(), source.ReadUInt32(), source.ReadUInt32());
                if (actionIndex >= actions.Length || actions[actionIndex].CounterpartSeat != seat || actions[actionIndex].Action != action || actions[actionIndex].Counts != statistics)
                    matches = false;
            }
        }

        if (matches && actionIndex == actions.Length)
        {
            // A flattened action snapshot has no slot for a native empty seat row.
            writer.Write(nativeStatus.AsSpan(start, (int)source.BaseStream.Position - start));

            return;
        }

        var bySeat = actions.GroupBy(action => action.CounterpartSeat).ToArray();
        writer.Write(bySeat.Length);
        foreach (var seat in bySeat)
        {
            writer.Write(seat.Key);
            writer.Write(seat.Count());
            foreach (var action in seat)
            {
                writer.Write((int)action.Action);
                writer.Write(action.Counts.Total);
                writer.Write(action.Counts.Acceptances);
                writer.Write(action.Counts.Refusals);
                writer.Write(action.Counts.Ignored);
            }
        }
    }

    private static AgreementProgress ReadAgreement(BinaryReader reader)
    {
        return new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
    }

    private static RoomRequestProgress ReadRequest(BinaryReader reader)
    {
        return new(reader.ReadByte(), reader.ReadInt32(), reader.ReadInt32())
        {
            ActionGroupIndex = reader.ReadInt32(),
            MeetingRoom = reader.ReadInt32(),
            Action = (CampusAction)reader.ReadInt32()
        };
    }

    private static T[] ReadVector<T>(BinaryReader reader, Func<BinaryReader, T> readRecord)
    {
        var result = new T[reader.ReadInt32()];
        for (int index = 0; index < result.Length; index++)
            result[index] = readRecord(reader);

        return result;
    }

    internal static string? NormalizePartnerName(string? name)
    {
        if (name is null)
            return null;

        Span<byte> field = stackalloc byte[PartnerNameSize - 1];
        var encoded = field[..PackPartnerName(name, field)];
        int terminator = encoded.IndexOf((byte)0);

        return PartnerEncoding.GetString(terminator < 0 ? encoded : encoded[..terminator]);
    }

    private static int PackPartnerName(string name, Span<byte> field)
    {
        PartnerEncoding.GetEncoder().Convert(name, field, flush: true, out _, out int byteCount, out _);
        return byteCount;
    }

    private static string? ReadPartnerName(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        if (end == 0)
            return null;

        return PartnerEncoding.GetString(end < 0 ? field : field[..end]);
    }

    private static EncounterCounterProgress[] ReadEncounterCounters(ReadOnlySpan<byte> fixedFields)
    {
        var counters = new List<EncounterCounterProgress>();
        for (int offset = FirstAssessmentOffset; offset < PartnerNamesOffset; offset += sizeof(int))
        {
            int count = BinaryPrimitives.ReadInt32LittleEndian(fixedFields[(offset - FixedStartOffset)..]);
            int initial = offset < FirstEncounterTotalOffset ? -1 : 0;
            if (count != initial)
                counters.Add(OriginalEncounterCounterIds.FromOffset(offset, count));
        }

        for (int offset = FirstPairCounterOffset; offset < FixedEndOffset; offset += sizeof(int))
        {
            int count = BinaryPrimitives.ReadInt32LittleEndian(fixedFields[(offset - FixedStartOffset)..]);
            if (count != 0)
                counters.Add(OriginalEncounterCounterIds.FromOffset(offset, count));
        }

        return counters.ToArray();
    }

    private static void WriteFixedFields(Span<byte> fields, MemoryProgress memory)
    {
        if (memory.FixedCounters is { } fixedCounters)
        {
            BinaryPrimitives.WriteInt32LittleEndian(fields, fixedCounters.FightVictories);
            BinaryPrimitives.WriteInt32LittleEndian(fields[sizeof(int)..], fixedCounters.ClassesSkipped);
            BinaryPrimitives.WriteInt32LittleEndian(fields[(2 * sizeof(int))..], fixedCounters.WinsOverOthers);
            BinaryPrimitives.WriteInt32LittleEndian(fields[(3 * sizeof(int))..], fixedCounters.PartnerCount);
            BinaryPrimitives.WriteInt32LittleEndian(fields[(4 * sizeof(int))..], fixedCounters.Rejections);
        }

        for (int index = 0; index < memory.ActivityWords.Length; index++)
            BinaryPrimitives.WriteInt32LittleEndian(fields[(ActivityOffset - FixedStartOffset + index * sizeof(int))..], memory.ActivityWords[index]);

        foreach (var counter in memory.EncounterCounters)
            BinaryPrimitives.WriteInt32LittleEndian(fields[(OriginalEncounterCounterIds.ToOffset(counter) - FixedStartOffset)..], counter.Count);

        for (int index = 0; index < memory.EncounterPartners.Length; index++)
        {
            if (memory.EncounterPartners[index] is not { } partner)
                continue;

            var field = fields.Slice(PartnerNamesOffset - FixedStartOffset + index * PartnerNameSize, PartnerNameSize);
            if (partner == ReadPartnerName(field))
                continue;

            field.Clear();
            PackPartnerName(partner, field[..^1]);
        }
    }

    private static HistoryProgress ReadHistory(BinaryReader reader)
    {
        byte kind = reader.ReadByte();
        int payload = reader.ReadInt32();
        sbyte age = reader.ReadSByte();
        var seats = new int[reader.ReadUInt16()];
        for (int index = 0; index < seats.Length; index++)
            seats[index] = reader.ReadByte();

        return new(payload, age, seats, kind);
    }

    private static void WriteHistory(BinaryWriter writer, int type, HistoryProgress[] entries)
    {
        writer.Write(entries.Length);
        foreach (var entry in entries)
        {
            writer.Write(entry.NativeKind ?? (byte)type);
            writer.Write(entry.Payload);
            writer.Write(entry.AgeClass);
            writer.Write((ushort)entry.Seats.Length);
            foreach (int seat in entry.Seats)
                writer.Write((byte)seat);
        }
    }
}
