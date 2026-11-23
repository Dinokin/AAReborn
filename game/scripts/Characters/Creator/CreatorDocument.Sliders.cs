using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private sealed record AauSliderEdit(AauSliderValue[] Original, AauSliderValue[] Updated);
    private Dictionary<int, AauSliderEdit> _aauSliderEdits = [];

    internal AauSliderValue[]? EditedAauSliders
    {
        get
        {
            return _aauSliderEdits.GetValueOrDefault(AauStyleIndex)?.Updated;
        }
    }

    internal AauSliderValue[]? AauSliderValues()
    {
        return EditedAauSliders ?? AauCardMetadata.ReadSliderValues(ImportedCard, AauStyleIndex);
    }

    internal void SetAauSlider(IReadOnlyList<AauSliderId> sliders, float amount)
    {
        var previous = _aauSliderEdits.GetValueOrDefault(AauStyleIndex);
        var original = previous?.Original ?? AauCardMetadata.ReadSliderValues(ImportedCard, AauStyleIndex) ??
            throw new InvalidDataException("Could not read this card's AA2U sliders.");
        var current = previous?.Updated ?? original;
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

        var edits = new Dictionary<int, AauSliderEdit>(_aauSliderEdits);
        if (updated.AsSpan().SequenceEqual(original))
            edits.Remove(AauStyleIndex);
        else
            edits[AauStyleIndex] = new(original, updated);

        _aauSliderEdits = edits;
    }

    private bool HasSameAauSliderEdits(CreatorDocument other)
    {
        if (ReferenceEquals(_aauSliderEdits, other._aauSliderEdits))
            return true;
        if (_aauSliderEdits.Count != other._aauSliderEdits.Count)
            return false;
        foreach (var (index, edit) in _aauSliderEdits)
        {
            if (!other._aauSliderEdits.TryGetValue(index, out var compared) || !edit.Updated.AsSpan().SequenceEqual(compared.Updated))
                return false;
        }

        return true;
    }

    internal ReadOnlySpan<byte> WriteAauSliderEdits(ReadOnlySpan<byte> sourceChunk)
    {
        if (_aauSliderEdits.Count == 0)
            return sourceChunk;

        return AauCardMetadata.WriteSliders(sourceChunk, _aauSliderEdits.ToDictionary(
            style => style.Key,
            style => style.Value.Updated));
    }
}
