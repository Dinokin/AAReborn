namespace AAReborn.Gameplay.Class.Social;

internal enum CampusActivityWord
{
    ActivePeriods,
    Contacts
}

internal sealed partial class CampusSocialStatus
{
    private const int ActivityWordRows = 2;
    private const int MemoryFixedCounterCount = 5;
    private const int MemoryRomanceCounterOffset = 3;
    private const uint MemoryCounterMaximum = 9999u;

    private const int MaximumEncounterCounter = 9999;
    private const int PartnerCount = 3;

    private readonly int[] _activityWords = new int[GameSession.SeatCount * ActivityWordRows];

    private readonly Dictionary<EncounterCounterKey, int> _encounterCounters = [];
    private readonly string?[] _encounterPartners = new string?[PartnerCount];
    private readonly int[] _fixedCounters = new int[MemoryFixedCounterCount];

    internal int PairEncounterCount(int seat) => (uint)seat < GameSession.SeatCount ? EncounterCounter(EncounterCounterKind.PairEncounters, seat) : 0;

    internal int PairContactCount(int seat) => (uint)seat < GameSession.SeatCount ? ActivityWord(CampusActivityWord.Contacts, seat) : 0;

    internal bool PairEncounterFlag(int seat) => (uint)seat < GameSession.SeatCount && EncounterCounter(EncounterCounterKind.OwnerRouteFlags, seat) != 0;

    internal int FixedCounter(int index) => _fixedCounters[index];

    internal int RomanceCounter(int index)
    {
        int fixedCounterIndex = index + MemoryRomanceCounterOffset;

        return FixedCounter(fixedCounterIndex);
    }

    internal void IncrementRomanceCounter(int index)
    {
        int fixedCounterIndex = index + MemoryRomanceCounterOffset;
        IncrementFixedCounter(fixedCounterIndex);
    }

    internal void IncrementFixedCounter(int index)
    {
        // Native victory, skipping and romance writers cap their respective counters at 9999.
        var incremented = unchecked((uint)(_fixedCounters[index] + 1));
        _fixedCounters[index] = (int)Math.Min(incremented, MemoryCounterMaximum);
        _planningCopy = null;
    }

    internal bool HasSeatFlag(int seat) => (uint)seat < GameSession.SeatCount && ActivityWord(CampusActivityWord.Contacts, seat) != 0;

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

        EncounterCounterKind kind = AssessmentOrPartners(counter);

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

    private static int InitialEncounterCounter(EncounterCounterKind kind) =>
        // 518540 initializes the three assessment grades and two ranks to -1.
        kind is >= EncounterCounterKind.IntelligenceAssessment and <= EncounterCounterKind.StrengthRank ? -1 : 0;

    internal static int SavedEncounterCounter(MemoryProgress saved, EncounterCounterKind kind, int? seat = null)
    {
        return saved.EncounterCounters.FirstOrDefault(counter => counter.Kind == kind && counter.CounterpartSeat == seat)?.Count ?? InitialEncounterCounter(kind);
    }

    internal int EncounterCounter(EncounterCounterKind kind, int? seat = null) => _encounterCounters.GetValueOrDefault(new EncounterCounterKey(kind, seat), InitialEncounterCounter(kind));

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

        if (kind == EncounterCounterKind.PairEncounters && _activityOpinionOwner is { } owner && seat is int target && (uint)target < GameSession.SeatCount && (previous == 0 || count == 0))
        {
            bool hadManyPartners = HasManyOpinionPartners();
            _encounterCounters[new EncounterCounterKey(kind, seat)] = count;
            owner.InvalidateActivityOpinion(target);

            if (hadManyPartners != HasManyOpinionPartners())
                owner.InvalidatePartnerCountOpinions();
        }
        else
        {
            _encounterCounters[new EncounterCounterKey(kind, seat)] = count;
        }

        _planningCopy = null;
    }

    private static int ActivityIndex(CampusActivityWord kind, int seat) => (int)kind * GameSession.SeatCount + seat;

    internal int ActivityWord(CampusActivityWord kind, int seat) => _activityWords[ActivityIndex(kind, seat)];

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

    internal string? EncounterPartner(int partnerSlot) => _encounterPartners[partnerSlot];

    internal void SetEncounterPartner(int partnerSlot, string name)
    {
        _encounterPartners[partnerSlot] = name;
        _planningCopy = null;
    }

    private readonly record struct EncounterCounterKey(EncounterCounterKind Kind, int? Seat);
}