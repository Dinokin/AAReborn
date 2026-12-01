namespace AAReborn.Gameplay.Class.Social;

internal enum CampusActivityWord
{
    ActivePeriods,
    Contacts
}

internal sealed partial class CampusSocialStatus
{
    private const int MaximumEncounterCounter = 9999;
    private const int PartnerCount = 3;
    private readonly record struct EncounterCounterKey(EncounterCounterKind Kind, int? Seat);
    private readonly Dictionary<EncounterCounterKey, int> _encounterCounters = [];
    private readonly string?[] _encounterPartners = new string?[PartnerCount];

    internal int Counter(MemberStatusCounter counter)
    {
        if (counter is >= MemberStatusCounter.FightVictories and <= MemberStatusCounter.Rejections)
            return _fixedCounters[(int)counter];

        int count = EncounterCounter(AssessmentOrPartners(counter));

        return counter == MemberStatusCounter.EncounterPartnerCount ? unchecked((ushort)count) : count;
    }

    internal void SetCounter(MemberStatusCounter counter, int amount)
    {
        if (counter is >= MemberStatusCounter.FightVictories and <= MemberStatusCounter.Rejections)
        {
            if (_fixedCounters[(int)counter] != amount)
            {
                _fixedCounters[(int)counter] = amount;
                _planningCopy = null;
            }

            return;
        }

        var kind = AssessmentOrPartners(counter);
        if (counter == MemberStatusCounter.EncounterPartnerCount)
            amount = (EncounterCounter(kind) & ~ushort.MaxValue) | unchecked((ushort)amount);

        SetEncounterCounter(kind, amount);
    }

    internal static int SavedCounter(MemoryProgress saved, MemberStatusCounter counter)
    {
        if (counter is >= MemberStatusCounter.FightVictories and <= MemberStatusCounter.Rejections)
            return saved.FixedCounters?.Counter(counter) ?? 0;

        int count = SavedEncounterCounter(saved, AssessmentOrPartners(counter));

        return counter == MemberStatusCounter.EncounterPartnerCount ? unchecked((ushort)count) : count;
    }

    private static EncounterCounterKind AssessmentOrPartners(MemberStatusCounter counter)
    {
        return counter switch
        {
            MemberStatusCounter.AcademicGrade => EncounterCounterKind.IntelligenceAssessment,
            MemberStatusCounter.SportsGrade => EncounterCounterKind.StrengthAssessment,
            MemberStatusCounter.ClubGrade => EncounterCounterKind.ClubAssessment,
            MemberStatusCounter.EncounterPartnerCount => EncounterCounterKind.UniquePartners,
            _ => throw new ArgumentOutOfRangeException(nameof(counter))
        };
    }

    private static int InitialEncounterCounter(EncounterCounterKind kind)
    {
        // 518540 initializes the three assessment grades and two ranks to -1.
        return kind is >= EncounterCounterKind.IntelligenceAssessment and <= EncounterCounterKind.StrengthRank ? -1 : 0;
    }

    internal static int SavedEncounterCounter(MemoryProgress saved, EncounterCounterKind kind, int? seat = null)
    {
        return saved.EncounterCounters.FirstOrDefault(counter => counter.Kind == kind && counter.CounterpartSeat == seat)?.Count ?? InitialEncounterCounter(kind);
    }

    internal int EncounterCounter(EncounterCounterKind kind, int? seat = null)
    {
        return _encounterCounters.GetValueOrDefault(new(kind, seat), InitialEncounterCounter(kind));
    }

    internal void AddEncounterCounter(EncounterCounterKind kind, int amount, int? seat = null, bool capped = true)
    {
        if (amount == 0)
            return;

        int total = EncounterCounter(kind, seat) + amount;
        SetEncounterCounter(kind, capped ? Math.Clamp(total, 0, MaximumEncounterCounter) : total, seat);
    }

    internal void SetEncounterCounter(EncounterCounterKind kind, int count, int? seat = null)
    {
        int previous = EncounterCounter(kind, seat);
        if (previous == count)
            return;

        if (kind == EncounterCounterKind.PairEncounters && _activityOpinionOwner is { } owner &&
            seat is int target && (uint)target < GameSession.SeatCount && (previous == 0 || count == 0))
        {
            bool hadManyPartners = HasManyOpinionPartners();
            _encounterCounters[new(kind, seat)] = count;
            owner.InvalidateActivityOpinion(target);
            if (hadManyPartners != HasManyOpinionPartners())
                owner.InvalidatePartnerCountOpinions();
        }
        else
        {
            _encounterCounters[new(kind, seat)] = count;
        }

        _planningCopy = null;
    }

    private static int ActivityIndex(CampusActivityWord kind, int seat)
    {
        return (int)kind * GameSession.SeatCount + seat;
    }

    internal int ActivityWord(CampusActivityWord kind, int seat)
    {
        return _activityWords[ActivityIndex(kind, seat)];
    }

    internal void SetActivityWord(CampusActivityWord kind, int seat, int count)
    {
        int index = ActivityIndex(kind, seat);
        if (_activityWords[index] == count)
            return;

        _activityWords[index] = count;
        _planningCopy = null;
    }

    internal void IncrementContactActivity(int seat)
    {
        SetActivityWord(CampusActivityWord.Contacts, seat, Math.Clamp(ActivityWord(CampusActivityWord.Contacts, seat) + 1, 0, MaximumEncounterCounter));
    }

    internal string? EncounterPartner(int partnerSlot)
    {
        return _encounterPartners[partnerSlot];
    }

    internal void SetEncounterPartner(int partnerSlot, string name)
    {
        _encounterPartners[partnerSlot] = name;
        _planningCopy = null;
    }

}
