using System.Text;

internal static class CreatorNames
{
    private static Assets? _owner;
    private static readonly Dictionary<int, (string[] Family, string[] Given)> Cache = [];

    private static (string[] Family, string[] Given) Read(int gender)
    {
        if (gender is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(gender));
        }

        if (!ReferenceEquals(_owner, Assets.Instance))
        {
            _owner = Assets.Instance;
            Cache.Clear();
        }
        if (Cache.TryGetValue(gender, out var names))
        {
            return names;
        }
        // Original maker tables: column 0 is the row ID, 1 surname, 2 given name.
        var bytes = Assets.Instance.ReadMember("jg2e00_00_00", $"jg2e_00_00_{gender:00}_00.lst");
        if (bytes is null)
        {
            throw new InvalidDataException("The original name database is missing.");
        }

        var rows = CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetString(bytes)
            .Split('\n')
            .Select(
                line => line.TrimEnd('\r').Split('\t'))
            .Where(
                c => c.Length >= 3 && int.TryParse(c[0], out _))
            .ToArray();
        names = (rows.Select(
            c => c[1])
            .Where(
                s => s != "0" && !string.IsNullOrWhiteSpace(s))
            .ToArray(),
            rows.Select(
                c => c[2])
                .Where(
                    s => s != "0" && !string.IsNullOrWhiteSpace(s))
                .ToArray());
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
