using System.Buffers.Binary;
using System.Text;

internal sealed partial class CampusSocialStatus
{
    private const int FixedStart = 0x1dc;
    private const int PartnerNameStart = 0x20c;
    private const int PartnerNameSize = 32;
    private const int PartnerCodePage = 932;
    private const int EncounterActivityFlagsOffset = 0x26c;
    private const int FirstAssessmentOffset = 0x1f0;
    private const int LastAssessmentOffset = 0x200;
    private const int MaximumEncounterCounter = 9999;
    private const int PartnerCount = 3;
    private static readonly Encoding PartnerEncoding = CodePagesEncodingProvider.Instance.GetEncoding(PartnerCodePage)!;
    private readonly Dictionary<int, int> _encounterWords = new();
    private readonly string?[] _encounterPartners = new string?[PartnerCount];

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

        if (_original is not null)
        {
            int storedOffset = _original.StatusLayout.FixedStart + nativeWordOffset - FixedStart;
            var storedWordBytes = _original.Status.AsSpan(storedOffset);

            return BinaryPrimitives.ReadInt32LittleEndian(storedWordBytes);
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
            Changed = _fixedCountersChanged = true;

            return;
        }
        if (nativeWordOffset >= EncounterActivityFlagsOffset && nativeWordOffset < EncounterActivityFlagsOffset + _activityFlags.Length && nativeWordOffset % sizeof(int) == 0)
        {
            int flagOffset = nativeWordOffset - EncounterActivityFlagsOffset;
            var activityWordBytes = _activityFlags.AsSpan(flagOffset);
            BinaryPrimitives.WriteInt32LittleEndian(activityWordBytes, statusWord);
            Changed = _flagsChanged = true;

            return;
        }
        _encounterWords[nativeWordOffset] = statusWord;
        Changed = true;
    }

    internal string? EncounterPartner(int partnerSlot)
    {
        if (_encounterPartners[partnerSlot] is { } name)
        {
            return name;
        }

        if (_original is null)
        {
            return null;
        }

        int storedNameOffset = _original.StatusLayout.FixedStart + PartnerNameStart - FixedStart + partnerSlot * PartnerNameSize;
        var nameBytes = _original.Status.AsSpan(storedNameOffset, PartnerNameSize);
        int terminatorIndex = nameBytes.IndexOf((byte)0);

        var nameField = terminatorIndex < 0 ? nameBytes : nameBytes[..terminatorIndex];

        return PartnerEncoding.GetString(nameField);
    }

    internal void SetEncounterPartner(int partnerSlot, string name)
    {
        _encounterPartners[partnerSlot] = name;
        Changed = true;
    }

    private byte[] WithEncounterStatus(byte[] statusBytes, NativeStatusLayout layout)
    {
        if (_encounterWords.Count == 0 && _encounterPartners.All(
            name => name is null))
        {
            return statusBytes;
        }

        byte[] updated = (byte[])statusBytes.Clone();
        foreach (var (nativeWordOffset, statusWord) in _encounterWords)
        {
            int storedOffset = layout.FixedStart + nativeWordOffset - FixedStart;
            var storedWordBytes = updated.AsSpan(storedOffset);
            BinaryPrimitives.WriteInt32LittleEndian(storedWordBytes, statusWord);
        }

        for (int partnerSlot = 0; partnerSlot < _encounterPartners.Length; partnerSlot++)
        {
            if (_encounterPartners[partnerSlot] is not { } name)
            {
                continue;
            }

            int storedNameOffset = layout.FixedStart + PartnerNameStart - FixedStart + partnerSlot * PartnerNameSize;
            var nameBytes = updated.AsSpan(storedNameOffset, PartnerNameSize);
            nameBytes.Clear();
            var nameField = nameBytes[..^1];
            PartnerEncoding.GetEncoder().Convert(
                name,
                nameField,
                flush: true,
                out _,
                out _,
                out _);
        }

        return updated;
    }
}
