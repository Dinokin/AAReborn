using System.Buffers.Binary;
using System.Text;

internal sealed partial class CampusSocialStatus
{
    private const int FixedStart = 0x1dc;
    private const int PartnerNameStart = 0x20c;
    private const int PartnerNameSize = 32;
    private static readonly Encoding PartnerEncoding = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
    private readonly Dictionary<int, int> _encounterWords = new();
    private readonly string?[] _encounterPartners = new string?[3];

    internal int EncounterWord(int offset)
    {
        // These serialized words also have live typed owners. Read those
        // owners first so daily aging and fixed-counter writers are visible.
        if (offset >= FixedStart && offset < FixedStart + sizeof(int) * _fixedCounters.Length && offset % 4 == 0)
        {
            return _fixedCounters[(offset - FixedStart) / sizeof(int)];
        }

        if (offset >= 0x26c && offset < 0x26c + _activityFlags.Length && offset % 4 == 0)
        {
            return ReadFlag(offset - 0x26c);
        }

        if (_encounterWords.TryGetValue(offset, out int changed))
        {
            return changed;
        }

        if (_original is not null)
        {
            return BinaryPrimitives.ReadInt32LittleEndian(
                _original.Status.AsSpan(_original.StatusLayout.FixedStart + offset - FixedStart));
        }

        // 518540 / InitialStatus: the three assessment grades and two ranks
        // start at -1. Treating them as zero loses the first lowest-grade result.
        return offset is >= 0x1f0 and <= 0x200 && offset % 4 == 0 ? -1 : 0;
    }

    internal void IncrementEncounterWord(int offset, int amount, bool capped = true)
    {
        if (amount == 0)
        {
            return;
        }

        int total = EncounterWord(offset) + amount;
        SetEncounterWord(offset, capped ? Math.Clamp(total, 0, 9999) : total);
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
        if (offset >= 0x26c && offset < 0x26c + _activityFlags.Length && offset % 4 == 0)
        {
            BinaryPrimitives.WriteInt32LittleEndian(_activityFlags.AsSpan(offset - 0x26c), value);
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

        return PartnerEncoding.GetString(end < 0 ? bytes : bytes[..end]);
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
            BinaryPrimitives.WriteInt32LittleEndian(updated.AsSpan(layout.FixedStart + offset - FixedStart), value);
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
            PartnerEncoding.GetEncoder().Convert(
                name,
                field[..^1],
                flush: true,
                out _,
                out _,
                out _);
        }

        return updated;
    }
}
