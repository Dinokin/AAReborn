using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal static class OriginalCreatorItems
{
    private const int FirstItemColumn = 1;
    private const string ItemPack = "jg2e00_00_00";
    private const string ItemTable = "jg2e_00_03_00_00.lst";

    internal static List<string> Read(CreatorItem item)
    {
        byte[] itemTableBytes = Assets.Instance.ReadMember(ItemPack, ItemTable)
            ?? throw new InvalidDataException("The original creator item database is missing.");
        int itemColumn = FirstItemColumn + (int)item;
        var choices = new List<string>();
        foreach (string line in OriginalTableFormat.ReadLines(itemTableBytes))
        {
            string[] columns = line.Split('\t');
            if (columns.Length <= itemColumn || !int.TryParse(columns[0], CultureInfo.InvariantCulture, out _))
                continue;

            string itemName = columns[itemColumn];
            if (itemName.Length > 0)
                choices.Add(itemName);
        }

        if (choices.Count == 0)
            throw new InvalidDataException("The original creator item database is empty.");

        return choices;
    }
}
