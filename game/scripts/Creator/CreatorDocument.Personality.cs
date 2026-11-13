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
        int offset = CreatorPersonality.ItemOffset(item);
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

        int start = RosterCard.PreviewLength(ImportedCard) + offset;
        var bytes = ImportedCard.AsSpan(start, CreatorPersonality.ItemBufferLength);

        return ReadText(bytes);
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
        string value = CreatorPersonality.RandomItem(item);
        string owner = Family + Given;
        if (owner.Length == 0)
        {
            return value;
        }

        // The original maker joins the nonempty names, の, then the selected item.
        return owner + "の" + value;
    }

    private static void ValidateItemText(string value)
    {
        int characterCount = value.EnumerateRunes().Count();
        ReadOnlySpan<char> invalidCharacters = ['\0', '\r', '\n'];
        var text = value.AsSpan();
        if (characterCount > CreatorPersonality.MaximumItemCharacters || text.IndexOfAny(invalidCharacters) >= 0)
        {
            throw new InvalidDataException("Invalid character item text.");
        }
    }

    internal void SetItem(CreatorItem item, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ValidateItemText(value);
        if (value == GetItem(item))
        {
            return;
        }

        switch (item)
        {
            case CreatorItem.Lover:
                LoverItem = value;
                break;
            case CreatorItem.Friend:
                FriendItem = value;
                break;
            case CreatorItem.Sexual:
                SexualItem = value;
                break;
        }
    }
}
