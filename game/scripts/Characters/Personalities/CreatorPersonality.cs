using System.Globalization;
using System.Text;

internal enum CreatorItem
{
    Lover = 0,
    Friend = 1,
    Sexual = 2,
}

internal enum CreatorPreference
{
    Kissing = 0,
    BreastGroping = 1,
    VaginalPlay = 2,
    PenilePlay = 3,
    Cunnilingus = 4,
    Fellatio = 5,
    DoggyStyle = 6,
    Femdom = 7,
    AnalPlay = 8,
    NoCondom = 9,
    Swallowing = 10,
    Creampies = 11,
    Bukkake = 12,
}

internal static class CreatorPersonality
{
    internal const int PreferenceOffset = 0x6c9;
    internal const int ItemBufferLength = 260;
    internal const int MaximumItemCharacters = ItemBufferLength - 1;
    private const int FirstItemOffset = 0x74b;
    private const int ShiftJisCodePage = 932;
    private const int FirstItemColumn = 1;
    private const string ItemPack = "jg2e00_00_00";
    private const string ItemTable = "jg2e_00_03_00_00.lst";

    internal static readonly (CreatorPreference Preference, string Label)[] Preferences =
    [
        (CreatorPreference.Kissing, "Kissing"),
        (CreatorPreference.BreastGroping, "Breast Groping"),
        (CreatorPreference.VaginalPlay, "Vaginal Play"),
        (CreatorPreference.PenilePlay, "Penile Play"),
        (CreatorPreference.Cunnilingus, "Cunnilingus"),
        (CreatorPreference.Fellatio, "Fellatio"),
        (CreatorPreference.DoggyStyle, "Doggy Style"),
        (CreatorPreference.Femdom, "Femdom"),
        (CreatorPreference.AnalPlay, "Anal Play"),
        (CreatorPreference.NoCondom, "No Condom"),
        (CreatorPreference.Swallowing, "Swallowing"),
        (CreatorPreference.Creampies, "Creampies"),
        (CreatorPreference.Bukkake, "Bukkake"),
    ];

    internal static readonly (CreatorItem Item, string Label)[] Items =
    [
        (CreatorItem.Lover, "Lover's Item"),
        (CreatorItem.Friend, "Friend's Item"),
        (CreatorItem.Sexual, "Sexual Item"),
    ];

    internal static string PreferenceKey(CreatorPreference preference)
    {
        return $"preference{(int)preference}";
    }

    internal static int ItemOffset(CreatorItem item)
    {
        if (!Enum.IsDefined(item))
        {
            throw new ArgumentOutOfRangeException(nameof(item));
        }

        return FirstItemOffset + (int)item * ItemBufferLength;
    }

    internal static string RandomItem(CreatorItem item)
    {
        if (!Enum.IsDefined(item))
        {
            throw new ArgumentOutOfRangeException(nameof(item));
        }

        byte[] itemTableBytes = Assets.Instance.ReadMember(ItemPack, ItemTable)
            ?? throw new InvalidDataException("The original creator item database is missing.");
        string table = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!.GetString(itemTableBytes);
        int itemColumn = FirstItemColumn + (int)item;
        var choices = new List<string>();
        using var reader = new StringReader(table);
        while (reader.ReadLine() is { } line)
        {
            string[] columns = line.Split('\t');
            if (columns.Length > itemColumn && int.TryParse(columns[0], CultureInfo.InvariantCulture, out _))
            {
                string itemName = columns[itemColumn];
                if (itemName.Length > 0)
                {
                    choices.Add(itemName);
                }
            }
        }

        if (choices.Count == 0)
        {
            throw new InvalidDataException("The original creator item database is empty.");
        }

        int selected = Random.Shared.Next(choices.Count);

        return choices[selected];
    }
}
