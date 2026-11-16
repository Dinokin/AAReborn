using System.Buffers.Binary;
using System.Text;

internal sealed partial class CampusSocialState
{
    private const int RecordCodePage = 932;
    private const int OpinionFlagCount = 61;
    private const int OpinionFlagOffset = 4;
    private const int DefaultRosterOpinion = 9;
    private const int RosterHighestLoveLoverOpinionOffset = 0x13;
    private const int RosterHighestLoveNonLoverOpinionOffset = 0x17;
    private const int RosterOtherStrongLoveOpinionOffset = 0x1b;
    private const int RosterHighestLikeOpinionOffset = 0x1f;
    private const int RosterOtherStrongLikeOpinionOffset = 0x20;
    private const int RosterLikeAxis = 1;
    private const int RosterStrongRelationshipLevel = 0;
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

        var relation = _relationships[(ownerSeat, subjectSeat)];
        owner.RefreshRelationOpinion(subjectSeat, relation);
        bool lover = owner.HasLover(subjectSeat);
        bool strongLove = relation.Levels[0] == 0;
        bool highestLove = IsHighestLove(ownerSeat, subjectSeat);
        bool highestLoveLover = lover && strongLove && highestLove;
        bool highestLoveNonLover = !lover && strongLove && highestLove;
        bool otherStrongLove = !lover && strongLove && !highestLove;
        owner.SetOpinion(subjectSeat, RosterHighestLoveLoverOpinionOffset, highestLoveLover);
        owner.SetOpinion(subjectSeat, RosterHighestLoveNonLoverOpinionOffset, highestLoveNonLover);
        owner.SetOpinion(subjectSeat, RosterOtherStrongLoveOpinionOffset, otherStrongLove);
        bool strongLike = relation.Levels[RosterLikeAxis] == RosterStrongRelationshipLevel;
        bool highestLike = strongLike && !Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other =>
            {
                var key = (ownerSeat, other);
                int count = _relationships.TryGetValue(key, out var towardOther)
                    ? towardOther.Counts[RosterLikeAxis] : owner.OrdinarySavedLikeCount(other);

                return OrdinaryMatrixLevel(ownerSeat, other, RosterLikeAxis) == RosterStrongRelationshipLevel && count > relation.Counts[RosterLikeAxis];
            });
        bool highestLikeNonLover = !lover && highestLike;
        bool otherStrongLike = !lover && strongLike && !highestLike;
        owner.SetOpinion(subjectSeat, RosterHighestLikeOpinionOffset, highestLikeNonLover);
        owner.SetOpinion(subjectSeat, RosterOtherStrongLikeOpinionOffset, otherStrongLike);

        bool HasFlag(int index)
        {
            global::CampusSocialState.Actor receiverOwner = owner;
            int computedTarget = subjectSeat;
            int computedField = index + OpinionFlagOffset;

            return receiverOwner.Opinion(computedTarget, computedField);
        }

        foreach (int index in OpinionPriority)
        {
            if (HasFlag(index))
            {
                return index;
            }
        }

        var candidates = Enumerable.Range(0, OpinionFlagCount)
            .Where(
                HasFlag)
            .ToArray();

        return candidates.Length == 0 ? DefaultRosterOpinion : candidates[Draw() % candidates.Length];
    }

    // 0x4c3780 scales the three displayed bars.
    internal float RankingScore(int seat, int category)
    {
        if (category == PopularityRankingCategory)
        {
            float computedValue = Popularity(seat) / MaximumPopularityScore;

            return Math.Clamp(computedValue, 0f, 1f);
        }

        if (!_actors.TryGetValue(seat, out var actor))
        {
            return 0f;
        }
        float score = (actor.Values[category] - RankingValueMinimum) / RankingValueRange;

        return Math.Clamp(score, 0f, 1f);
    }

    internal IndividualRecord ReadIndividualRecord(int seat, RosterMember member, NativeMemberState? saved)
    {
        // Runtime status 0x1dc..0x208 is the twelve-word fixed section of 0x518540.
        int[] counters = [0x1e8, 0x208, 0x1ec, 0x1dc, 0x1e4, 0x1e0];
        int[] grades = [0x1f0, 0x1f4, 0x1f8];
        Span<byte> fields = Span<byte>.Empty;
        if (member.NativeCard is { } card)
        {
            int previewLength = RosterCard.PreviewLength(card);
            fields = card.AsSpan(previewLength);
        }
        var items = new string[RecordItemCount];
        var partners = new string[RecordItemCount];
        for (int index = 0; index < items.Length; index++)
        {
            var targetItems = items;
            int itemIndex = index;
            string item = "";
            if (fields.Length >= RecordCardMinimumBytes)
            {
                int itemOffset = RecordItemsOffset + index * RecordItemBytes;
                var itemData = fields.Slice(itemOffset, RecordItemBytes);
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

        int[] computedCounters = values;
        int[] computedGrades = grades.Select(
            offset => LiveActor(seat, member)?.Status.EncounterWord(offset) ??
                RecordWord(saved, offset, -1)).ToArray();
        string[] computedPartners = partners;
        string[] computedItems = items;
        string computedNotes = "";
        if (fields.Length >= RecordNotesEnd)
        {
            var noteData = fields.Slice(RecordNotesOffset, RecordNotesBytes);
            computedNotes = ReadRecordText(noteData, inverted: true);
        }

        return new IndividualRecord(
            computedCounters,
            computedGrades,
            computedPartners,
            computedItems,
            computedNotes);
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
        Span<byte> fields = Span<byte>.Empty;
        if (member.NativeCard is { } card)
        {
            int previewLength = RosterCard.PreviewLength(card);
            fields = card.AsSpan(previewLength);
        }
        int compatibility = 0;
        if (fields.Length >= RecordCompatibilityMinimumBytes)
        {
            int compatibilityOffset = RecordCompatibilityOffset + target * sizeof(int);
            var compatibilityField = fields[compatibilityOffset..];
            compatibility = BinaryPrimitives.ReadInt32LittleEndian(compatibilityField);
        }
        compatibility = actor?.CompatibilityWith(target) ?? compatibility;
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
        int offset = saved.StatusLayout.FixedStart + runtimeOffset - RecordFixedOffset;
        var data = status.AsSpan(offset);

        return BinaryPrimitives.ReadInt32LittleEndian(data);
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

        var text = decoded[..length];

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
