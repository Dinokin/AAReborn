using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    internal const int MaximumItemCharacters = 259;
    private const int MaximumStatisticTier = 4;
    private const uint StatisticRankBandSize = 100;
    private const int TraitSlots = 38;

    internal int Personality => (int)Get(PersonalityField);

    // Null retains the imported value in older AAReborn cards without these properties.
    public string? LoverItem { get; set; }

    public string? FriendItem { get; set; }

    public string? SexualItem { get; set; }

    internal void SetTrait(int traitIndex, bool enabled)
    {
        var traitKey = $"trait{traitIndex}";

        if ((uint)traitIndex >= TraitSlots)
            throw new ArgumentOutOfRangeException(nameof(traitIndex));

        uint traitFlag = enabled ? 1u : 0u;
        Set(traitKey, traitFlag);
    }

    internal void SetStatistic(string key, int tier)
    {
        if (key is not ("intelligence" or "strength") || tier is < 0 or > MaximumStatisticTier)
            throw new ArgumentOutOfRangeException(nameof(tier));

        // AA2Play 0x539F30 / 0x53A090. Choose once when edited, never during preview/render.
        ReadOnlySpan<int> low =
        [
            100,
            200,
            400,
            600,
            800
        ];

        ReadOnlySpan<int> high =
        [
            199,
            399,
            599,
            799,
            899
        ];

        Random random = Random.Shared;
        int minimumStatisticValue = low[tier];
        int maximumExclusive = high[tier] + 1;
        var statisticValue = (uint)random.Next(minimumStatisticValue, maximumExclusive);
        var statisticTier = (uint)tier;
        Set(key, statisticTier);
        string statisticValueKey = key + "Value";
        Set(statisticValueKey, statisticValue);
        string statisticRankKey = key + "Rank";
        uint statisticRank = statisticValue / StatisticRankBandSize - 1;
        Set(statisticRankKey, statisticRank);
    }

    internal string GetItem(CreatorItem item)
    {
        if (!Enum.IsDefined(item))
            throw new ArgumentOutOfRangeException(nameof(item));

        string? edited = EditedItem(item);

        if (edited is not null)
        {
            ValidateItemText(edited);

            return edited;
        }

        if (ImportedCard.Length == 0)
            return "";

        return RosterCard.ReadCreatorItem(ImportedCard, item);
    }

    private string? EditedItem(CreatorItem item)
    {
        return item switch
        {
            CreatorItem.Lover => LoverItem,
            CreatorItem.Friend => FriendItem,
            CreatorItem.Sexual => SexualItem,
            _ => null
        };
    }

    internal string CreateRandomItem(CreatorItem item)
    {
        if (!Enum.IsDefined(item))
            throw new ArgumentOutOfRangeException(nameof(item));

        List<string> choices = OriginalCreatorItems.Read(item);
        string itemName = choices[Random.Shared.Next(choices.Count)];
        string ownerName = Family + Given;

        if (ownerName.Length == 0)
            return itemName;

        return ownerName + "'s " + itemName;
    }

    private static void ValidateItemText(string itemText)
    {
        int characterCount = itemText.EnumerateRunes().Count();

        ReadOnlySpan<char> invalidCharacters =
        [
            '\0',
            '\r',
            '\n'
        ];

        ReadOnlySpan<char> text = itemText.AsSpan();

        if (characterCount > MaximumItemCharacters || text.IndexOfAny(invalidCharacters) >= 0)
            throw new InvalidDataException("Invalid character item text.");
    }

    internal void SetItem(CreatorItem item, string itemText)
    {
        ArgumentNullException.ThrowIfNull(itemText);
        ValidateItemText(itemText);

        if (itemText == GetItem(item))
            return;

        switch (item)
        {
            case CreatorItem.Lover:
                LoverItem = itemText;

                break;
            case CreatorItem.Friend:
                FriendItem = itemText;

                break;
            case CreatorItem.Sexual:
                SexualItem = itemText;

                break;
        }
    }
}