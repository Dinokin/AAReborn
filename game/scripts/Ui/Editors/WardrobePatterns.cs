using System.Globalization;
using AAReborn.AssetLoading;

namespace AAReborn.Ui.Editors;

internal static class WardrobePatterns
{
    internal static IReadOnlyList<Choice> List(int style, bool skirt)
    {
        IReadOnlyList<int> patternIds = Assets.Instance.ClothingPatternIds(style, skirt);

        var choices = new List<Choice>(patternIds.Count + 1)
        {
            new(0, "Plain")
        };

        for (var index = 0; index < patternIds.Count; index++)
        {
            int id = patternIds[index];
            choices.Add(new Choice(id, id.ToString("D3", CultureInfo.InvariantCulture)));
        }

        return choices;
    }

    internal readonly record struct Choice(int Id, string Label);
}