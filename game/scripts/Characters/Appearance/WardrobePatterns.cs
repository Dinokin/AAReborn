using AAReborn.AssetLoading;

namespace AAReborn.Characters.Appearance;

internal static class WardrobePatterns
{
    internal static WardrobeOutfit MatchAvailablePatterns(WardrobeOutfit outfit)
    {
        foreach (bool skirt in new[]
        {
            true, false
        })
        {
            WardrobePattern pattern = outfit.Pattern(skirt);

            if (pattern.Id != 0 && !Assets.Instance.ClothingPatternIds(outfit.Style, skirt).Contains(pattern.Id))
                outfit = outfit.WithPattern(skirt, pattern with
                {
                    Id = 0
                });
        }

        return outfit;
    }

    internal static IReadOnlyList<Choice> List(int style, bool skirt)
    {
        var choices = new List<Choice>
        {
            new(0, "Plain")
        };

        foreach (int id in Assets.Instance.ClothingPatternIds(style, skirt))
        {
            FormattableString patternLabelFormat = $"{id:D3}";
            string label = FormattableString.Invariant(patternLabelFormat);
            var choice = new Choice(id, label);
            choices.Add(choice);
        }

        return choices;
    }

    internal readonly record struct Choice(int Id, string Label);
}