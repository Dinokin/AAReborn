using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private sealed record AauSliderEdit(AauSliderValue[] Original, AauSliderValue[] Updated);
    private AauSliderEdit? _aauSliderEdit;

    internal AauSliderValue[]? EditedAauSliders => _aauSliderEdit?.Updated;

    internal AauSliderValue[]? AauSliderValues()
    {
        return EditedAauSliders ?? AauCardMetadata.ReadSliderValues(ImportedCard);
    }

    internal void SetAauSlider(IReadOnlyList<AauSliderId> sliders, float amount)
    {
        var original = _aauSliderEdit?.Original ?? AauCardMetadata.ReadSliderValues(ImportedCard) ??
            throw new InvalidDataException("Could not read this card's AA2U sliders.");
        var current = _aauSliderEdit?.Updated ?? original;
        var records = new List<AauSliderValue>(current);
        foreach (var id in sliders)
        {
            int index = records.FindIndex(record => record.Id == id);
            if (amount == CardModelOverrides.SliderNeutral(id))
            {
                if (index >= 0)
                    records.RemoveAt(index);
            }
            else if (index >= 0)
            {
                records[index] = new(id, amount);
            }
            else
            {
                records.Add(new(id, amount));
            }
        }

        var updated = records.ToArray();
        if (updated.AsSpan().SequenceEqual(current))
            return;

        _aauSliderEdit = updated.AsSpan().SequenceEqual(original) ? null : new(original, updated);
    }

    internal bool HasSameAauSliderEdits(CreatorDocument other)
    {
        if (ReferenceEquals(_aauSliderEdit, other._aauSliderEdit))
            return true;

        return _aauSliderEdit is not null && other._aauSliderEdit is not null &&
            _aauSliderEdit.Updated.AsSpan().SequenceEqual(other._aauSliderEdit.Updated);
    }

    internal ReadOnlySpan<byte> WriteAauSliderEdits(ReadOnlySpan<byte> sourceChunk)
    {
        return EditedAauSliders is { } records ? AauCardMetadata.WriteSliders(sourceChunk, records) : sourceChunk;
    }
}
