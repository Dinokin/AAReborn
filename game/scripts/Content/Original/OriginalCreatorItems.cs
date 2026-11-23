using System.Text;
using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Characters.Personalities;

namespace AAReborn.Content.Original;

internal static class OriginalCreatorItems
{
    private const int ShiftJisCodePage = 932;
    private const int FirstItemColumn = 1;
    private const string ItemPack = "jg2e00_00_00";
    private const string ItemTable = "jg2e_00_03_00_00.lst";

    internal static List<string> Read(CreatorItem item)
    {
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

        return choices;
    }
}
