using System.Text;

internal static class CreatorCatalog
{
    internal sealed record Hair(
        int Id,
        string Name,
        string Archive,
        string Model);
    private static readonly Encoding Text = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
    private static Assets? _owner;
    private static readonly Dictionary<int, List<Hair>> HairCache = [];
    private static readonly Dictionary<int, List<(int Id, string Name)>> FaceCache = [];
    private static readonly Dictionary<int, List<(int Id, string Name)>> PersonalityCache = [];

    private static void CheckOwner()
    {
        if (ReferenceEquals(_owner, Assets.Instance))
        {
            return;
        }

        _owner = Assets.Instance;
        HairCache.Clear();
        PersonalityCache.Clear();
        FaceCache.Clear();
    }

    internal static List<(int Id, string Name)> Faces(int gender)
    {
        CheckOwner();
        if (FaceCache.TryGetValue(gender, out var cached))
        {
            return cached;
        }

        var faces = new List<(int Id, string Name)>();
        var labels = new Dictionary<int, string>();
        if (Assets.Instance.ReadFaceNames() is { } names)
        {
            foreach (string line in Text.GetString(names).Split('\n'))
            {
                int colon = line.IndexOf(':');
                if (colon < 0 || !int.TryParse(line[..colon].Trim(), out int id))
                {
                    continue;
                }

                string label = line[(colon + 1)..].Trim();
                if (label.Length > 0 && label != "--NOT SPECIFIED--")
                {
                    labels[id] = label;
                }
            }
        }

        string prefix = gender == 0 ? "S" : "A";
        for (int id = 0; id < 256; id++)
        {
            string name = $"{prefix}00_10_{id:00}_00.xx";
            if (Assets.Instance.ReadMember("jg2e01_00_00", name) is not null || Assets.Instance.ReadRegisteredMember("jg2e01_", name) is not null)
            {
                faces.Add((id, labels.TryGetValue(id, out string? label) ? $"{id}: {label}" : $"Face {id:00}"));
            }
        }

        return FaceCache[gender] = faces;
    }

    internal static List<(int Id, string Name)> Personalities(int gender)
    {
        CheckOwner();
        if (PersonalityCache.TryGetValue(gender, out var cached))
        {
            return cached;
        }

        var entries = new Dictionary<int, string>();
        if (Assets.Instance.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst") is { } bytes)
        {
            foreach (string line in Text.GetString(bytes).Split('\n'))
            {
                var c = line.TrimEnd('\r').Split('\t');
                if (c.Length > 4 && int.TryParse(c[0], out int id) && int.TryParse(c[4], out int sex) && sex == gender)
                {
                    entries[id] = id < GameSettings.Personalities.Length ? GameSettings.Personalities[id] : c[2];
                }
            }
        }

        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string pack in Assets.Instance.MemberPacks("jg2p05_", registry))
        {
            if (Assets.Instance.ReadMember(pack, registry) is { } list)
            {
                foreach (string line in Text.GetString(list).Split('\n'))
                {
                    var c = line.TrimEnd('\r').Split('\t');
                    if (c.Length > 6 && int.TryParse(c[1], out int id) && int.TryParse(c[5], out int sex) && sex == gender &&
                        (c[6].StartsWith("a", StringComparison.Ordinal) || c[6].StartsWith("s", StringComparison.Ordinal)))
                    {
                        entries.TryAdd(id, id < GameSettings.Personalities.Length ? GameSettings.Personalities[id] : $"Personality {id}");
                    }
                }
            }
        }

        return PersonalityCache[gender] = entries.OrderBy(
            e => e.Key)
            .Select(
                e => (e.Key, e.Value))
            .ToList();
    }

    internal static List<Hair> Hairs(int kind)
    {
        CheckOwner();
        if (HairCache.TryGetValue(kind, out var cached))
        {
            return cached;
        }

        var result = new Dictionary<int, Hair>();
        string table = $"jg2e_00_02_{kind:00}_00.lst";
        if (Assets.Instance.ReadMember("jg2e00_00_00", table) is { } bytes)
        {
            var rows = Text.GetString(bytes).Split('\n');
            for (int row = 1; row < rows.Length && row <= 256; row++)
            {
                var columns = rows[row].TrimEnd('\r').Split('\t');
                if (columns.Length > 3 && columns[2].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                {
                    result[row - 1] = new(
                        row - 1,
                        $"Style {row - 1:00}",
                        columns[1],
                        columns[2]);
                }
            }
        }
        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string pack in Assets.Instance.MemberPacks($"jg2e02_{kind:00}_", registry))
        {
            if (Assets.Instance.ReadMember(pack, registry) is not { } list)
            {
                continue;
            }

            foreach (string line in Text.GetString(list).Split('\n'))
            {
                var c = line.TrimEnd('\r').Split('\t');
                if (c.Length > 9 && int.TryParse(c[1], out int id) && id is > 0 and <= 255 && c[6].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                {
                    result.TryAdd(id, new(
                        id,
                        $"Style {id:00}",
                        c[5],
                        c[6]));
                }
            }
        }
        // Slot zero is the native 'none' fallback when it has no registered mesh.
        result.TryAdd(0, new(
            0,
            "None",
            "",
            ""));

        return HairCache[kind] = result.Values.OrderBy(
            h => h.Id).ToList();
    }
}
