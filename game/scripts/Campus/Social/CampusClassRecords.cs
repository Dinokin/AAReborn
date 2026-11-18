using System.Buffers.Binary;
using System.Text;

internal sealed partial class CampusSocialState
{
    private const int RecordCodePage = 932;
    private const int OpinionFlagCount = 61;
    private const int OpinionFlagOffset = 4;
    private const int DefaultRosterOpinion = 9;
    private const int PopularityRankingCategory = 2;
    private const float MaximumPopularityScore = 1440f;
    private const int RankingValueMinimum = 100;
    private const float RankingValueRange = 899f;
    private const int RecordItemCount = 3;
    private const int RecordCardMinimumBytes = 0xa57;
    private const int RecordItemsOffset = 0x74b;
    private const int RecordItemBytes = 0x104;
    private const int RecordPartnersOffset = 48;
    private const int RecordPartnerBytes = 32;
    private const int RecordNotesOffset = 0x21d;
    private const int RecordNotesBytes = 0x200;
    private const int RecordNotesEnd = 0x41d;
    private const int RecordCompatibilityMinimumBytes = 0x74b;
    private const int RecordCompatibilityOffset = 0x6e7;
    private const int RecordFixedOffset = 0x1dc;
    private const int FirstCompatibilityBoundary = 99;
    private const int SecondCompatibilityBoundary = 199;
    private const int ThirdCompatibilityBoundary = 399;
    private const int FourthCompatibilityBoundary = 699;
    private static readonly int[] OpinionPriority = [0, 1, 2, 4, 5, 6, 7, 8, 9, 59];
    private static readonly Encoding RecordText = CodePagesEncodingProvider.Instance.GetEncoding(RecordCodePage)!;

    // 0x4c0570 chooses the first priority flag, otherwise a random active flag, with 9 as its default.
    internal int? RosterOpinion(int ownerSeat, int subjectSeat)
    {
        if (ownerSeat == subjectSeat || ownerSeat == _playerSeat ||
            !_actors.TryGetValue(ownerSeat, out var owner) || !_actors.ContainsKey(subjectSeat))
        {
            return null;
        }

        bool HasFlag(int displayOpinionIndex)
        {
            global::CampusSocialState.Actor opinionOwner = owner;
            int opinionSubjectSeat = subjectSeat;
            int opinionField = displayOpinionIndex + OpinionFlagOffset;

            return opinionOwner.Opinion(opinionSubjectSeat, opinionField);
        }

        foreach (int priorityOpinionIndex in OpinionPriority)
        {
            if (HasFlag(priorityOpinionIndex))
            {
                return priorityOpinionIndex;
            }
        }

        var candidates = Enumerable.Range(0, OpinionFlagCount)
            .Where(
                HasFlag)
            .ToArray();

        return candidates.Length == 0 ? DefaultRosterOpinion : candidates[Draw() % candidates.Length];
    }

    // 0x4c3780 scales the three displayed bars.
    internal float RankingScore(int seat, int rankingCategory)
    {
        if (rankingCategory == PopularityRankingCategory)
        {
            float normalizedPopularity = Popularity(seat) / MaximumPopularityScore;

            return Math.Clamp(normalizedPopularity, 0f, 1f);
        }

        if (!_actors.TryGetValue(seat, out var actor))
        {
            return 0f;
        }
        float score = (actor.AbilityValues[rankingCategory] - RankingValueMinimum) / RankingValueRange;

        return Math.Clamp(score, 0f, 1f);
    }

    internal IndividualRecord ReadIndividualRecord(int seat, RosterMember member, NativeMemberState? saved)
    {
        // Runtime status 0x1dc..0x208 is the twelve-word fixed section of 0x518540.
        int[] counters = [0x1e8, 0x208, 0x1ec, 0x1dc, 0x1e4, 0x1e0];
        int[] grades = [0x1f0, 0x1f4, 0x1f8];
        Span<byte> cardFields = Span<byte>.Empty;
        if (member.NativeCard is { } card)
        {
            int previewLength = RosterCard.PreviewLength(card);
            cardFields = card.AsSpan(previewLength);
        }
        var items = new string[RecordItemCount];
        var partners = new string[RecordItemCount];
        for (int index = 0; index < items.Length; index++)
        {
            var targetItems = items;
            int itemIndex = index;
            string item = "";
            if (cardFields.Length >= RecordCardMinimumBytes)
            {
                int itemOffset = RecordItemsOffset + index * RecordItemBytes;
                var itemData = cardFields.Slice(itemOffset, RecordItemBytes);
                item = ReadRecordText(itemData, inverted: true);
            }
            targetItems[itemIndex] = item;
            var targetPartners = partners;
            int partnerIndex = index;
            string partner = "";
            if (saved is not null)
            {
                var status = saved.Status;
                int partnerOffset = saved.StatusLayout.FixedStart + RecordPartnersOffset + index * RecordPartnerBytes;
                var partnerData = status.AsSpan(partnerOffset, RecordPartnerBytes);
                partner = ReadRecordText(partnerData);
            }
            targetPartners[partnerIndex] = partner;
        }
        var counterValues = counters.Select(
            counterOffset => RecordWord(saved, counterOffset, 0) & 0xffff).ToArray();
        if (LiveActor(seat, member) is { } actor)
        {
            counterValues[1] = actor.Status.EncounterWord(0x208) & 0xffff;
            for (int partnerSlot = 0; partnerSlot < partners.Length; partnerSlot++)
            {
                partners[partnerSlot] = actor.Status.EncounterPartner(partnerSlot) ?? partners[partnerSlot];
            }
        }

        int[] recordCounters = counterValues;
        int[] assessmentOutcomes = grades.Select(
            assessmentOffset => LiveActor(seat, member)?.Status.EncounterWord(assessmentOffset) ??
                RecordWord(saved, assessmentOffset, -1)).ToArray();
        string[] recordPartners = partners;
        string[] recordItems = items;
        string recordNotes = "";
        if (cardFields.Length >= RecordNotesEnd)
        {
            var noteData = cardFields.Slice(RecordNotesOffset, RecordNotesBytes);
            recordNotes = ReadRecordText(noteData, inverted: true);
        }

        return new IndividualRecord(
            recordCounters,
            assessmentOutcomes,
            recordPartners,
            recordItems,
            recordNotes);
    }

    internal PairRecord ReadPairRecord(
        int ownerSeat,
        RosterMember member,
        NativeMemberState? saved,
        int targetSeat)
    {
        // 0x4c2d20 reads the first character's directional record for the second seat.
        int[] offsets = [0x334, 0x398, 0x3fc, 0x460, 0x4c4, 0x528, 0x58c, 0x5f0, 0x654, 0x6b8];
        var counts = new int[offsets.Length];
        var actor = LiveActor(ownerSeat, member);
        for (int index = 0; index < counts.Length; index++)
        {
            int counterOffset = offsets[index] + targetSeat * 4;
            int storedCounter = actor?.Status.EncounterWord(counterOffset) ?? RecordWord(saved, counterOffset, 0);
            counts[index] = storedCounter * (index >= 6 ? 3 : 1) & 0xffff;
        }
        Span<byte> cardFields = Span<byte>.Empty;
        if (member.NativeCard is { } card)
        {
            int previewLength = RosterCard.PreviewLength(card);
            cardFields = card.AsSpan(previewLength);
        }
        int compatibility = 0;
        if (cardFields.Length >= RecordCompatibilityMinimumBytes)
        {
            int compatibilityOffset = RecordCompatibilityOffset + targetSeat * sizeof(int);
            var compatibilityField = cardFields[compatibilityOffset..];
            compatibility = BinaryPrimitives.ReadInt32LittleEndian(compatibilityField);
        }
        compatibility = actor?.CompatibilityWith(targetSeat) ?? compatibility;
        int? band = compatibility == 0 ? null : compatibility switch
        {
            <= FirstCompatibilityBoundary => 0,
            <= SecondCompatibilityBoundary => 1,
            <= ThirdCompatibilityBoundary => 2,
            <= FourthCompatibilityBoundary => 3,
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
        if (saved is null)
        {
            return initial;
        }

        var status = saved.Status;
        int serializedOffset = saved.StatusLayout.FixedStart + runtimeOffset - RecordFixedOffset;
        var wordBytes = status.AsSpan(serializedOffset);

        return BinaryPrimitives.ReadInt32LittleEndian(wordBytes);
    }

    private static string ReadRecordText(ReadOnlySpan<byte> encodedBytes, bool inverted = false)
    {
        Span<byte> decoded = stackalloc byte[encodedBytes.Length];
        int decodedByteCount = 0;
        foreach (byte encodedByte in encodedBytes)
        {
            byte character = inverted ? (byte)~encodedByte : encodedByte;
            if (character == 0)
            {
                break;
            }

            decoded[decodedByteCount++] = character;
        }

        var text = decoded[..decodedByteCount];

        return RecordText.GetString(text).Trim();
    }
}

internal sealed record IndividualRecord(
    int[] Counters,
    int[] Grades,
    string[] Partners,
    string[] Items,
    string Notes);
internal sealed record PairRecord(int? Compatibility, int[] Counters);
