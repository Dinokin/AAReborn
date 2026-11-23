using System.Buffers.Binary;
using AAReborn.Content.Original;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialStatus
{
    private const int FixedStart = 0x1dc;
    private const int EncounterActivityFlagsOffset = 0x26c;
    private const int FirstAssessmentOffset = 0x1f0;
    private const int LastAssessmentOffset = 0x200;
    private const int MaximumEncounterCounter = 9999;
    private const int PartnerCount = 3;
    private readonly Dictionary<int, int> _encounterWords = new();
    private readonly string?[] _encounterPartners = new string?[PartnerCount];

    internal int Counter(MemberStatusCounter counter)
    {
        int word = EncounterWord(CounterWordOffset(counter));

        return counter == MemberStatusCounter.EncounterPartnerCount ? unchecked((ushort)word) : word;
    }

    internal void SetCounter(MemberStatusCounter counter, int amount)
    {
        int offset = CounterWordOffset(counter);
        if (counter == MemberStatusCounter.EncounterPartnerCount)
            amount = (EncounterWord(offset) & ~ushort.MaxValue) | unchecked((ushort)amount);

        SetEncounterWord(offset, amount);
    }

    internal static int SavedCounter(MemoryProgress saved, MemberStatusCounter counter)
    {
        int initial = counter is >= MemberStatusCounter.AcademicGrade and <= MemberStatusCounter.ClubGrade ? -1 : 0;
        int word = SavedEncounterWord(saved, CounterWordOffset(counter), initial);

        return counter == MemberStatusCounter.EncounterPartnerCount ? unchecked((ushort)word) : word;
    }

    private static int CounterWordOffset(MemberStatusCounter counter)
    {
        return counter switch
        {
            >= MemberStatusCounter.FightVictories and <= MemberStatusCounter.Rejections => FixedStart + (int)counter * sizeof(int),
            MemberStatusCounter.AcademicGrade => OriginalEncounterCounterIds.ScalarOffset(EncounterCounterKind.IntelligenceAssessment),
            MemberStatusCounter.SportsGrade => OriginalEncounterCounterIds.ScalarOffset(EncounterCounterKind.StrengthAssessment),
            MemberStatusCounter.ClubGrade => OriginalEncounterCounterIds.ScalarOffset(EncounterCounterKind.ClubAssessment),
            MemberStatusCounter.EncounterPartnerCount => OriginalEncounterCounterIds.ScalarOffset(EncounterCounterKind.UniquePartners),
            _ => throw new ArgumentOutOfRangeException(nameof(counter))
        };
    }

    internal static int SavedEncounterWord(MemoryProgress saved, int offset, int initial)
    {
        int fixedIndex = (offset - FixedStart) / sizeof(int);
        if (offset >= FixedStart && offset % sizeof(int) == 0 && fixedIndex <= (int)MemberStatusCounter.Rejections && saved.FixedCounters is { } fixedCounters)
            return fixedCounters.Counter((MemberStatusCounter)fixedIndex);

        int activityIndex = (offset - EncounterActivityFlagsOffset) / sizeof(int);
        if (offset >= EncounterActivityFlagsOffset && offset % sizeof(int) == 0 && (uint)activityIndex < saved.ActivityWords.Length)
            return saved.ActivityWords[activityIndex];

        return saved.EncounterCounters.FirstOrDefault(counter => OriginalEncounterCounterIds.ToOffset(counter) == offset)?.Count ?? initial;
    }

    internal int EncounterWord(int nativeWordOffset)
    {
        // These serialized words also have live typed owners. Read those
        // owners first so daily aging and fixed-counter writers are visible.
        if (nativeWordOffset >= FixedStart && nativeWordOffset < FixedStart + sizeof(int) * _fixedCounters.Length && nativeWordOffset % 4 == 0)
        {
            return _fixedCounters[(nativeWordOffset - FixedStart) / sizeof(int)];
        }

        if (nativeWordOffset >= EncounterActivityFlagsOffset && nativeWordOffset < EncounterActivityFlagsOffset + _activityFlags.Length && nativeWordOffset % sizeof(int) == 0)
        {
            int activityFlagOffset = nativeWordOffset - EncounterActivityFlagsOffset;

            return ReadFlag(activityFlagOffset);
        }

        if (_encounterWords.TryGetValue(nativeWordOffset, out int changed))
        {
            return changed;
        }

        // 518540 / InitialStatus: the three assessment grades and two ranks
        // start at -1. Treating them as zero loses the first lowest-grade result.
        return nativeWordOffset is >= FirstAssessmentOffset and <= LastAssessmentOffset && nativeWordOffset % sizeof(int) == 0 ? -1 : 0;
    }

    internal void IncrementEncounterWord(int nativeWordOffset, int amount, bool capped = true)
    {
        if (amount == 0)
        {
            return;
        }

        int total = EncounterWord(nativeWordOffset) + amount;
        int updatedWordOffset = nativeWordOffset;
        int updatedCount = capped ? Math.Clamp(total, 0, MaximumEncounterCounter) : total;
        SetEncounterWord(updatedWordOffset, updatedCount);
    }

    internal void SetEncounterWord(int nativeWordOffset, int statusWord)
    {
        if (EncounterWord(nativeWordOffset) == statusWord)
        {
            return;
        }

        if (nativeWordOffset >= FixedStart && nativeWordOffset < FixedStart + sizeof(int) * _fixedCounters.Length && nativeWordOffset % 4 == 0)
        {
            _fixedCounters[(nativeWordOffset - FixedStart) / sizeof(int)] = statusWord;
            Changed = true;

            return;
        }
        if (nativeWordOffset >= EncounterActivityFlagsOffset && nativeWordOffset < EncounterActivityFlagsOffset + _activityFlags.Length && nativeWordOffset % sizeof(int) == 0)
        {
            int flagOffset = nativeWordOffset - EncounterActivityFlagsOffset;
            var activityWordBytes = _activityFlags.AsSpan(flagOffset);
            BinaryPrimitives.WriteInt32LittleEndian(activityWordBytes, statusWord);
            Changed = true;

            return;
        }
        _encounterWords[nativeWordOffset] = statusWord;
        Changed = true;
    }

    internal string? EncounterPartner(int partnerSlot)
    {
        return _encounterPartners[partnerSlot];
    }

    internal void SetEncounterPartner(int partnerSlot, string name)
    {
        _encounterPartners[partnerSlot] = name;
        Changed = true;
    }

    internal void SetAauEncounterPartner(int partnerSlot, string name)
    {
        // DEVIATION: original uses the process locale; now applies the native save field encoding. Reason: consistent text and fixed byte width on both platforms.
        SetEncounterPartner(partnerSlot, RestoreEncounterPartnerName(name)!);
    }

}
