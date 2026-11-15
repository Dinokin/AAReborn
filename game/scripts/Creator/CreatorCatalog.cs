using System.Text;

internal static partial class CreatorCatalog
{
    internal readonly record struct Choice(int Id, string Name)
    {
        internal string? FileName
        {
            get;
            init;
        }
    }

    internal sealed record Hair(
        int Id,
        string Name,
        string Archive,
        string Model);
    private const int ShiftJisCodePage = 932;
    private const int PersonalityGenderColumn = 4;
    private const int PersonalityNameColumn = 2;
    private const int RegistryIdColumn = 1;
    private const int RegistryGenderColumn = 5;
    private const int RegistryModelColumn = 6;
    private const int HairModelColumn = 2;
    private const int HairArchiveColumn = 1;
    private const int HairMinimumColumnCount = 4;
    private const int HairRegistryMinimumColumnCount = 10;
    private const int HairRegistryArchiveColumn = 5;
    private const int MaximumHairId = 255;
    private const int HairRowCount = 256;
    private static readonly Encoding Text = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private static Assets? _owner;
    private static readonly Dictionary<int, List<Hair>> HairCache = [];
    private static readonly Dictionary<int, List<Choice>> FaceCache = [];
    private static readonly Dictionary<int, List<Choice>> PersonalityCache = [];

    internal static List<string> EyeTextures(bool highlight)
    {
        string directory = highlight ? "texture/hilight" : "texture/eye";

        return Assets.Instance.DataFileNames(directory)
            .Where(
                name => Path.GetExtension(name).ToLowerInvariant() is ".bmp" or ".png" or ".tga" or ".dds")
            .ToList();
    }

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

    internal static List<Choice> Faces(int gender)
    {
        CheckOwner();
        if (FaceCache.TryGetValue(gender, out var cached))
        {
            return cached;
        }

        const int faceCount = 256;
        var faces = new List<Choice>();
        var labels = new Dictionary<int, string>();
        if (Assets.Instance.ReadFaceNames() is { } names)
        {
            foreach (string line in Text.GetString(names).Split('\n'))
            {
                int colon = line.IndexOf(':');
                if (colon < 0)
                {
                    continue;
                }

                string idText = line[..colon].Trim();
                if (!int.TryParse(idText, out int id))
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
        for (int id = 0; id < faceCount; id++)
        {
            string name = $"{prefix}00_10_{id:00}_00.xx";
            if (Assets.Instance.ReadMember("jg2e01_00_00", name) is not null || Assets.Instance.ReadRegisteredMember("jg2e01_", name) is not null)
            {
                string label = labels.TryGetValue(id, out string? registeredLabel) ? $"{id}: {registeredLabel}" : $"Face {id:00}";
                var face = new Choice(id, label);
                faces.Add(face);
            }
        }

        return FaceCache[gender] = faces;
    }

    internal static List<Choice> Personalities(int gender)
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
                if (c.Length > PersonalityGenderColumn && int.TryParse(c[0], out int id) && int.TryParse(c[PersonalityGenderColumn], out int sex) && sex == gender)
                {
                    entries[id] = id < GameSettings.Personalities.Length ? GameSettings.Personalities[id] : c[PersonalityNameColumn];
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
                    if (c.Length > RegistryModelColumn && int.TryParse(c[RegistryIdColumn], out int id) && int.TryParse(c[RegistryGenderColumn], out int sex) && sex == gender &&
                        (c[RegistryModelColumn].StartsWith("a", StringComparison.Ordinal) || c[RegistryModelColumn].StartsWith("s", StringComparison.Ordinal)))
                    {
                        global::System.Collections.Generic.Dictionary<int, string> receiverEntries = entries;
                        int computedKey = id;
                        string computedValue = id < GameSettings.Personalities.Length ? GameSettings.Personalities[id] : $"Personality {id}";
                        receiverEntries.TryAdd(computedKey, computedValue);
                    }
                }
            }
        }

        return PersonalityCache[gender] = entries.OrderBy(
            e => e.Key)
            .Select(
                e => new Choice(e.Key, e.Value))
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
            for (int row = 1; row < rows.Length && row <= HairRowCount; row++)
            {
                var columns = rows[row].TrimEnd('\r').Split('\t');
                if (columns.Length >= HairMinimumColumnCount && columns[HairModelColumn].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                {
                    int id = row - 1;
                    string name = $"Style {id:00}";
                    result[id] = new(
                        id,
                        name,
                        columns[HairArchiveColumn],
                        columns[HairModelColumn]);
                }
            }
        }
        const string registry = "jg2p_00_00_00_00.lst";
        global::Assets receiverInstance4 = Assets.Instance;
        string computedPackPrefix = $"jg2e02_{kind:00}_";
        foreach (string pack in receiverInstance4.MemberPacks(computedPackPrefix, registry))
        {
            if (Assets.Instance.ReadMember(pack, registry) is not { } list)
            {
                continue;
            }

            foreach (string line in Text.GetString(list).Split('\n'))
            {
                var c = line.TrimEnd('\r').Split('\t');
                if (c.Length >= HairRegistryMinimumColumnCount && int.TryParse(c[RegistryIdColumn], out int id) && id is > 0 and <= MaximumHairId && c[RegistryModelColumn].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                {
                    global::System.Collections.Generic.Dictionary<int, global::CreatorCatalog.Hair> receiverResult = result;
                    int computedKey2 = id;
                    int computedId8 = id;
                    string computedName25 = $"Style {id:00}";
                    global::CreatorCatalog.Hair computedValue2 = new(
                        computedId8,
                        computedName25,
                        c[HairRegistryArchiveColumn],
                        c[RegistryModelColumn]);
                    receiverResult.TryAdd(computedKey2, computedValue2);
                }
            }
        }
        // Slot zero is the native 'none' fallback when it has no registered mesh.
        var none = new Hair(
            0,
            "None",
            "",
            "");
        result.TryAdd(0, none);

        return HairCache[kind] = result.Values.OrderBy(
            h => h.Id).ToList();
    }
}
