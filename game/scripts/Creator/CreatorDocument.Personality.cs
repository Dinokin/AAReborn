using System.Text;

internal sealed partial class CreatorDocument
{
    // Null retains the imported value in older AAReborn cards without these properties.
    public string? LoverItem
    {
        get;
        set;
    }

    public string? FriendItem
    {
        get;
        set;
    }

    public string? SexualItem
    {
        get;
        set;
    }

    internal string GetItem(CreatorItem item)
    {
        int itemOffset = CreatorPersonality.ItemOffset(item);
        string? edited = EditedItem(item);

        if (edited is not null)
        {
            ValidateItemText(edited);

            return edited;
        }

        if (ImportedCard.Length == 0)
        {
            return "";
        }

        int itemCardOffset = RosterCard.PreviewLength(ImportedCard) + itemOffset;
        var itemTextBytes = ImportedCard.AsSpan(itemCardOffset, CreatorPersonality.ItemBufferLength);

        return ReadText(itemTextBytes);
    }

    private string? EditedItem(CreatorItem item)
    {
        return item switch
        {
            CreatorItem.Lover => LoverItem,
            CreatorItem.Friend => FriendItem,
            CreatorItem.Sexual => SexualItem,
            _ => null,
        };
    }

    internal string CreateRandomItem(CreatorItem item)
    {
        string itemName = CreatorPersonality.RandomItem(item);
        string ownerName = Family + Given;
        if (ownerName.Length == 0)
        {
            return itemName;
        }

        return ownerName + "'s " + itemName;
    }

    private static void ValidateItemText(string itemText)
    {
        int characterCount = itemText.EnumerateRunes().Count();
        ReadOnlySpan<char> invalidCharacters = ['\0', '\r', '\n'];
        var text = itemText.AsSpan();
        if (characterCount > CreatorPersonality.MaximumItemCharacters || text.IndexOfAny(invalidCharacters) >= 0)
        {
            throw new InvalidDataException("Invalid character item text.");
        }
    }

    internal void SetItem(CreatorItem item, string itemText)
    {
        ArgumentNullException.ThrowIfNull(itemText);
        ValidateItemText(itemText);
        if (itemText == GetItem(item))
        {
            return;
        }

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
