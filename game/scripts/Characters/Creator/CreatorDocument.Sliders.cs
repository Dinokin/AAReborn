using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.AA2U.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    internal AauSliderValue[]? EditedAauSliders => CurrentLook.Sliders?.Updated;

    internal AauSliderValue[]? AauSliderValues() => EditedAauSliders ?? AauCardMetadata.ReadSliderValues(AppearanceCard);

    internal void SetAauSlider(AauSliderDefinition slider, float amount)
    {
        AauSliderValue[] original = CurrentLook.Sliders?.Original ?? AauCardMetadata.ReadSliderValues(AppearanceCard) ?? throw new InvalidDataException("Could not read this card's AA2U sliders.");
        AauSliderValue[] current = CurrentLook.Sliders?.Updated ?? original;
        var records = new List<AauSliderValue>(current);

        foreach (AauSliderId id in slider.Ids)
        {
            var index = 0;

            while (index < records.Count && records[index].Id != id)
                index++;

            if (amount == CardModelOverrides.SliderNeutral(id))
            {
                if (index < records.Count)
                    records.RemoveAt(index);
            }
            else if (index < records.Count)
            {
                records[index] = new AauSliderValue(id, amount);
            }
            else
            {
                records.Add(new AauSliderValue(id, amount));
            }
        }

        AauSliderValue[] updated = records.ToArray();

        if (updated.AsSpan().SequenceEqual(current))
            return;

        CurrentLook.Sliders = updated.AsSpan().SequenceEqual(original) ? null : new AauSliderEdit(original, updated);
    }

    private static bool SameSliders(AauSliderEdit? first, AauSliderEdit? second)
    {
        if (ReferenceEquals(first, second))
            return true;

        return first is not null && second is not null && first.Updated.AsSpan().SequenceEqual(second.Updated);
    }

    private sealed record AauSliderEdit(AauSliderValue[] Original, AauSliderValue[] Updated);
}