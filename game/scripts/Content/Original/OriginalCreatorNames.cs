using System.Text;
using AAReborn.AssetLoading;

namespace AAReborn.Content.Original;

internal static class OriginalCreatorNames
{
    private const int ShiftJisCodePage = 932;
    private const int RequiredColumns = 3;
    private const int FamilyColumn = 1;
    private const int GivenColumn = 2;

    private static Assets? _assetsOwner;
    private static readonly Dictionary<int, Names> Cache = [];

    internal static Names Read(int gender)
    {
        if (gender is not (0 or 1))
            throw new ArgumentOutOfRangeException(nameof(gender));

        if (!ReferenceEquals(_assetsOwner, Assets.Instance))
        {
            _assetsOwner = Assets.Instance;
            Cache.Clear();
        }

        if (Cache.TryGetValue(gender, out Names? names))
            return names;

        // Original maker tables: column 0 is the row ID, 1 surname, 2 given name.
        Assets assets = Assets.Instance;
        var nameTable = $"jg2e_00_00_{gender:00}_00.lst";
        byte[]? nameTableBytes = assets.ReadMember("jg2e00_00_00", nameTable);

        if (nameTableBytes is null)
            throw new InvalidDataException("The original name database is missing.");

        var family = new List<string>();
        var given = new List<string>();
        string text = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!.GetString(nameTableBytes);

        foreach (Range line in text.AsSpan().Split('\n'))
        {
            string[] columns = text.AsSpan(line).TrimEnd('\r').ToString().Split('\t');

            if (columns.Length < RequiredColumns || !int.TryParse(columns[0], out _))
                continue;

            if (columns[FamilyColumn] != "0" && !string.IsNullOrWhiteSpace(columns[FamilyColumn]))
                family.Add(columns[FamilyColumn]);

            if (columns[GivenColumn] != "0" && !string.IsNullOrWhiteSpace(columns[GivenColumn]))
                given.Add(columns[GivenColumn]);
        }

        names = new Names(family.ToArray(), given.ToArray());

        if (names.Family.Length == 0 || names.Given.Length == 0)
            throw new InvalidDataException("The original name database is empty.");

        return Cache[gender] = names;
    }

    internal sealed record Names(string[] Family, string[] Given);
}