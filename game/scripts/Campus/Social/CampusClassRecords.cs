using System.Buffers.Binary;
using System.Text;

internal sealed partial class CampusSocialState
{
    private static readonly int[] OpinionPriority = [0, 1, 2, 4, 5, 6, 7, 8, 9, 59];
    private static readonly Encoding RecordText = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    // 0x4c0570 chooses the first priority flag, otherwise a random active flag, with 9 as its default.
    internal int? RosterOpinion(int ownerSeat, int subjectSeat)
    {
        if (ownerSeat == subjectSeat || ownerSeat == _playerSeat ||
            !_actors.TryGetValue(ownerSeat, out var owner) || !_actors.ContainsKey(subjectSeat))
        {
            return null;
        }

        bool HasFlag(int index)
        {
            return owner.Opinion(subjectSeat, index + 4);
        }

        foreach (int index in OpinionPriority)
        {
            if (HasFlag(index))
            {
                return index;
            }
        }

        var candidates = Enumerable.Range(0, 61)
            .Where(HasFlag)
            .ToArray();

        return candidates.Length == 0 ? 9 : candidates[Draw() % candidates.Length];
    }

    // 0x4c3780 scales the three displayed bars.
    internal float RankingScore(int seat, int category)
    {
        if (category == 2)
        {
            return Math.Clamp(Popularity(seat) / 1440f, 0f, 1f);
        }

        return _actors.TryGetValue(seat, out var actor)
            ? Math.Clamp((actor.Values[category] - 100) / 899f, 0f, 1f) : 0f;
    }

    internal IndividualRecord ReadIndividualRecord(int seat, RosterMember member, NativeMemberState? saved)
    {
        // Runtime status 0x1dc..0x208 is the twelve-word fixed section of 0x518540.
        int[] counters = [0x1e8, 0x208, 0x1ec, 0x1dc, 0x1e4, 0x1e0];
        int[] grades = [0x1f0, 0x1f4, 0x1f8];
        var fields = member.NativeCard is { } card ? card.AsSpan(RosterCard.PreviewLength(card)) : Span<byte>.Empty;
        var items = new string[3];
        var partners = new string[3];
        for (int index = 0; index < items.Length; index++)
        {
            items[index] = fields.Length >= 0xa57
                ? ReadRecordText(fields.Slice(0x74b + index * 0x104, 0x104), inverted: true) : "";
            partners[index] = saved is null ? ""
                : ReadRecordText(saved.Status.AsSpan(saved.StatusLayout.FixedStart + 48 + index * 32, 32));
        }
        var values = counters.Select(
            offset => RecordWord(saved, offset, 0) & 0xffff).ToArray();
        if (LiveActor(seat, member) is { } actor)
        {
            values[1] = actor.Status.EncounterWord(0x208) & 0xffff;
            for (int index = 0; index < partners.Length; index++)
            {
                partners[index] = actor.Status.EncounterPartner(index) ?? partners[index];
            }
        }

        return new IndividualRecord(
            values,
            grades.Select(
                offset => LiveActor(seat, member)?.Status.EncounterWord(offset) ??
                RecordWord(saved, offset, -1)).ToArray(),
            partners,
            items,
            fields.Length >= 0x41d ? ReadRecordText(fields.Slice(0x21d, 0x200), inverted: true) : "");
    }

    internal PairRecord ReadPairRecord(
        int seat,
        RosterMember member,
        NativeMemberState? saved,
        int target)
    {
        // 0x4c2d20 reads the first character's directional record for the second seat.
        int[] offsets = [0x334, 0x398, 0x3fc, 0x460, 0x4c4, 0x528, 0x58c, 0x5f0, 0x654, 0x6b8];
        var counts = new int[offsets.Length];
        var actor = LiveActor(seat, member);
        for (int index = 0; index < counts.Length; index++)
        {
            int offset = offsets[index] + target * 4;
            int value = actor?.Status.EncounterWord(offset) ?? RecordWord(saved, offset, 0);
            counts[index] = value * (index >= 6 ? 3 : 1) & 0xffff;
        }
        var fields = member.NativeCard is { } card ? card.AsSpan(RosterCard.PreviewLength(card)) : Span<byte>.Empty;
        int compatibility = fields.Length >= 0x74b ? BinaryPrimitives.ReadInt32LittleEndian(fields[(0x6e7 + target * 4)..]) : 0;
        compatibility = actor?.CompatibilityWith(target) ?? compatibility;
        int? band = compatibility == 0 ? null : compatibility switch
        {
            <= 99 => 0,
            <= 199 => 1,
            <= 399 => 2,
            <= 699 => 3,
            _ => 4,
        };

        return new PairRecord(band, counts);
    }

    private Actor? LiveActor(int seat, RosterMember member)
    {
        return _actors.TryGetValue(seat, out var actor) && ReferenceEquals(actor.Card, member.NativeCard) ? actor : null;
    }

    private static int RecordWord(NativeMemberState? saved, int runtimeOffset, int initial)
    {
        return saved is null
        ? initial
        : BinaryPrimitives.ReadInt32LittleEndian(saved.Status.AsSpan(saved.StatusLayout.FixedStart + runtimeOffset - 0x1dc));
    }

    private static string ReadRecordText(ReadOnlySpan<byte> bytes, bool inverted = false)
    {
        Span<byte> decoded = stackalloc byte[bytes.Length];
        int length = 0;
        foreach (byte value in bytes)
        {
            byte character = inverted ? (byte)~value : value;
            if (character == 0)
            {
                break;
            }

            decoded[length++] = character;
        }

        return RecordText.GetString(decoded[..length]).Trim();
    }
}

internal sealed record IndividualRecord(
    int[] Counters,
    int[] Grades,
    string[] Partners,
    string[] Items,
    string Notes);
internal sealed record PairRecord(int? Compatibility, int[] Counters);
