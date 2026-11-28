using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private sealed record AauSliderEdit(AauSliderValue[] Original, AauSliderValue[] Updated);
    internal AauSliderValue[]? EditedAauSliders => CurrentLook.Sliders?.Updated;

    internal AauSliderValue[]? AauSliderValues()
    {
        return EditedAauSliders ?? AauCardMetadata.ReadSliderValues(AppearanceCard);
    }

    internal void SetAauSlider(IReadOnlyList<AauSliderId> sliders, float amount)
    {
        var original = CurrentLook.Sliders?.Original ?? AauCardMetadata.ReadSliderValues(AppearanceCard) ??
            throw new InvalidDataException("Could not read this card's AA2U sliders.");
        var current = CurrentLook.Sliders?.Updated ?? original;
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

        CurrentLook.Sliders = updated.AsSpan().SequenceEqual(original) ? null : new(original, updated);
    }

    private static bool SameSliders(AauSliderEdit? first, AauSliderEdit? second)
    {
        if (ReferenceEquals(first, second))
            return true;

        return first is not null && second is not null && first.Updated.AsSpan().SequenceEqual(second.Updated);
    }
}
