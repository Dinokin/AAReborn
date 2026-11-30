using AAReborn.Gameplay.AI;
using AAReborn.Characters;
using AAReborn.Characters.Personalities;
using AAReborn.Gameplay.Encounters;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int OpinionFlagCount = 61;
    private const int OpinionFlagOffset = 4;
    private const int DefaultRosterOpinion = 9;
    private const int PopularityRankingCategory = 2;
    private const float MaximumPopularityScore = 1440f;
    private const int RankingValueMinimum = 100;
    private const float RankingValueRange = 899f;
    private const int RecordItemCount = 3;
    private static readonly int[] OpinionPriority = [0, 1, 2, 4, 5, 6, 7, 8, 9, 59];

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
            global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor opinionOwner = owner;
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

        return candidates.Length == 0 ? DefaultRosterOpinion : candidates[CampusRandom.Draw() % candidates.Length];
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

    internal IndividualRecord ReadIndividualRecord(int seat, RosterMember member, MemberProgress? saved)
    {
        MemberStatusCounter[] counters =
        [
            MemberStatusCounter.PartnerCount,
            MemberStatusCounter.EncounterPartnerCount,
            MemberStatusCounter.Rejections,
            MemberStatusCounter.FightVictories,
            MemberStatusCounter.WinsOverOthers,
            MemberStatusCounter.ClassesSkipped,
        ];
        MemberStatusCounter[] grades = [MemberStatusCounter.AcademicGrade, MemberStatusCounter.SportsGrade, MemberStatusCounter.ClubGrade];
        var items = new string[RecordItemCount];
        var partners = new string[RecordItemCount];
        for (int index = 0; index < items.Length; index++)
        {
            items[index] = RosterCard.ReadRecordItem(member.NativeCard, (CreatorItem)index);
            partners[index] = saved?.Memory.EncounterPartners.ElementAtOrDefault(index)?.Trim() ?? "";
        }
        var counterValues = Array.ConvertAll(counters, SavedDisplayCounter);
        var actor = LiveActor(seat, member);
        if (actor is not null)
        {
            counterValues[1] = actor.Status.Counter(MemberStatusCounter.EncounterPartnerCount);
            for (int partnerSlot = 0; partnerSlot < partners.Length; partnerSlot++)
            {
                partners[partnerSlot] = actor.Status.EncounterPartner(partnerSlot) ?? partners[partnerSlot];
            }
        }

        int[] assessmentOutcomes = Array.ConvertAll(grades, ReadGrade);
        string recordNotes = RosterCard.ReadRecordDescription(member.NativeCard);

        counterValues[0] = RomanceCounter(seat, 0) ?? counterValues[0];
        counterValues[2] = RomanceCounter(seat, 1) ?? counterValues[2];
        counterValues[3] = LiveVictoryCount(seat);
        counterValues[5] = LiveClassesSkipped(seat);

        return new IndividualRecord(counterValues, assessmentOutcomes, partners, items, recordNotes);

        int SavedDisplayCounter(MemberStatusCounter counter)
        {
            return saved is null ? 0 : CampusSocialStatus.SavedCounter(saved.Memory, counter) & ushort.MaxValue;
        }

        int ReadGrade(MemberStatusCounter grade)
        {
            return actor?.Status.Counter(grade) ?? (saved is null ? -1 : CampusSocialStatus.SavedCounter(saved.Memory, grade));
        }
    }

    internal PairRecord ReadPairRecord(
        int ownerSeat,
        RosterMember member,
        MemberProgress? saved,
        int targetSeat)
    {
        // 0x4c2d20 reads the first character's directional record for the second seat.
        var counts = new int[(int)EncounterCounterKind.OralFinishes + 1];
        var actor = LiveActor(ownerSeat, member);
        for (int index = 0; index < counts.Length; index++)
        {
            var kind = (EncounterCounterKind)index;
            int storedCounter = actor?.Status.EncounterCounter(kind, targetSeat) ??
                (saved is null ? 0 : CampusSocialStatus.SavedEncounterCounter(saved.Memory, kind, targetSeat));
            counts[index] = storedCounter * (kind >= EncounterCounterKind.WeightedFinishes ? 3 : 1) & ushort.MaxValue;
        }
        int compatibility = actor?.CompatibilityWith(targetSeat) ?? RosterCard.ReadRecordCompatibility(member.NativeCard, targetSeat);
        int? band = compatibility == 0 ? null : CampusEncounterSession.BandForCompatibility(compatibility);

        return new PairRecord(band, counts);
    }

    private Actor? LiveActor(int seat, RosterMember member)
    {
        return _actors.TryGetValue(seat, out var actor) && actor.CharacterId == member.CharacterId ? actor : null;
    }

}

internal sealed record IndividualRecord(
    int[] Counters,
    int[] Grades,
    string[] Partners,
    string[] Items,
    string Notes);
internal sealed record PairRecord(int? Compatibility, int[] Counters);
