using System.Text;
using AAReborn.AssetLoading;

namespace AAReborn.Characters.Creator;

internal static class CreatorNames
{
    private sealed record Names(string[] Family, string[] Given);

    private const int ShiftJisCodePage = 932;
    private const int RequiredColumns = 3;
    private const int FamilyColumn = 1;
    private const int GivenColumn = 2;

    private static Assets? _assetsOwner;
    private static readonly Dictionary<int, Names> Cache = [];

    private static Names Read(int gender)
    {
        if (gender is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(gender));
        }

        if (!ReferenceEquals(_assetsOwner, Assets.Instance))
        {
            _assetsOwner = Assets.Instance;
            Cache.Clear();
        }
        if (Cache.TryGetValue(gender, out var names))
        {
            return names;
        }
        // Original maker tables: column 0 is the row ID, 1 surname, 2 given name.
        global::AAReborn.AssetLoading.Assets assets = Assets.Instance;
        string nameTable = $"jg2e_00_00_{gender:00}_00.lst";
        var nameTableBytes = assets.ReadMember("jg2e00_00_00", nameTable);
        if (nameTableBytes is null)
        {
            throw new InvalidDataException("The original name database is missing.");
        }

        var rows = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!.GetString(nameTableBytes)
            .Split('\n')
            .Select(
                line => line.TrimEnd('\r').Split('\t'))
            .Where(
                columns => columns.Length >= RequiredColumns && int.TryParse(columns[0], out _))
            .ToArray();
        var family = rows.Select(
            columns => columns[FamilyColumn])
            .Where(
                familyName => familyName != "0" && !string.IsNullOrWhiteSpace(familyName))
            .ToArray();
        var given = rows.Select(
            columns => columns[GivenColumn])
                .Where(
                    givenName => givenName != "0" && !string.IsNullOrWhiteSpace(givenName))
                .ToArray();
        names = new(family, given);
        if (names.Family.Length == 0 || names.Given.Length == 0)
        {
            throw new InvalidDataException("The original name database is empty.");
        }

        return Cache[gender] = names;
    }

    internal static string RandomFamily(int gender)
    {
        var names = Read(gender).Family;

        return names[Random.Shared.Next(names.Length)];
    }

    internal static string RandomGiven(int gender)
    {
        var names = Read(gender).Given;

        return names[Random.Shared.Next(names.Length)];
    }
}
