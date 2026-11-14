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

    internal int EncounterWord(int offset)
    {
        // These serialized words also have live typed owners. Read those
        // owners first so daily aging and fixed-counter writers are visible.
        if (offset >= FixedStart && offset < FixedStart + sizeof(int) * _fixedCounters.Length && offset % 4 == 0)
        {
            return _fixedCounters[(offset - FixedStart) / sizeof(int)];
        }

        if (offset >= EncounterActivityFlagsOffset && offset < EncounterActivityFlagsOffset + _activityFlags.Length && offset % sizeof(int) == 0)
        {
            int computedOffset = offset - EncounterActivityFlagsOffset;

            return ReadFlag(computedOffset);
        }

        if (_encounterWords.TryGetValue(offset, out int changed))
        {
            return changed;
        }

        if (_original is not null)
        {
            int storedOffset = _original.StatusLayout.FixedStart + offset - FixedStart;
            var field = _original.Status.AsSpan(storedOffset);

            return BinaryPrimitives.ReadInt32LittleEndian(field);
        }

        // 518540 / InitialStatus: the three assessment grades and two ranks
        // start at -1. Treating them as zero loses the first lowest-grade result.
        return offset is >= FirstAssessmentOffset and <= LastAssessmentOffset && offset % sizeof(int) == 0 ? -1 : 0;
    }

    internal void IncrementEncounterWord(int offset, int amount, bool capped = true)
    {
        if (amount == 0)
        {
            return;
        }

        int total = EncounterWord(offset) + amount;
        int computedOffset2 = offset;
        int computedValue = capped ? Math.Clamp(total, 0, MaximumEncounterCounter) : total;
        SetEncounterWord(computedOffset2, computedValue);
    }

    internal void SetEncounterWord(int offset, int value)
    {
        if (EncounterWord(offset) == value)
        {
            return;
        }

        if (offset >= FixedStart && offset < FixedStart + sizeof(int) * _fixedCounters.Length && offset % 4 == 0)
        {
            _fixedCounters[(offset - FixedStart) / sizeof(int)] = value;
            Changed = _fixedCountersChanged = true;

            return;
        }
        if (offset >= EncounterActivityFlagsOffset && offset < EncounterActivityFlagsOffset + _activityFlags.Length && offset % sizeof(int) == 0)
        {
            int flagOffset = offset - EncounterActivityFlagsOffset;
            var flag = _activityFlags.AsSpan(flagOffset);
            BinaryPrimitives.WriteInt32LittleEndian(flag, value);
            Changed = _flagsChanged = true;

            return;
        }
        _encounterWords[offset] = value;
        Changed = true;
    }

    internal string? EncounterPartner(int index)
    {
        if (_encounterPartners[index] is { } name)
        {
            return name;
        }

        if (_original is null)
        {
            return null;
        }

        int offset = _original.StatusLayout.FixedStart + PartnerNameStart - FixedStart + index * PartnerNameSize;
        var bytes = _original.Status.AsSpan(offset, PartnerNameSize);
        int end = bytes.IndexOf((byte)0);

        var nameField = end < 0 ? bytes : bytes[..end];

        return PartnerEncoding.GetString(nameField);
    }

    internal void SetEncounterPartner(int index, string name)
    {
        _encounterPartners[index] = name;
        Changed = true;
    }

    private byte[] WithEncounterStatus(byte[] bytes, NativeStatusLayout layout)
    {
        if (_encounterWords.Count == 0 && _encounterPartners.All(
            name => name is null))
        {
            return bytes;
        }

        byte[] updated = (byte[])bytes.Clone();
        foreach (var (offset, value) in _encounterWords)
        {
            int storedOffset = layout.FixedStart + offset - FixedStart;
            var field = updated.AsSpan(storedOffset);
            BinaryPrimitives.WriteInt32LittleEndian(field, value);
        }

        for (int index = 0; index < _encounterPartners.Length; index++)
        {
            if (_encounterPartners[index] is not { } name)
            {
                continue;
            }

            int offset = layout.FixedStart + PartnerNameStart - FixedStart + index * PartnerNameSize;
            var field = updated.AsSpan(offset, PartnerNameSize);
            field.Clear();
            var nameField = field[..^1];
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
