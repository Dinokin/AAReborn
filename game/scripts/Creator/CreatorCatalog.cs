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
    private static Assets? _assetsOwner;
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
        if (ReferenceEquals(_assetsOwner, Assets.Instance))
        {
            return;
        }

        _assetsOwner = Assets.Instance;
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
                if (!int.TryParse(idText, out int faceId))
                {
                    continue;
                }

                string label = line[(colon + 1)..].Trim();
                if (label.Length > 0 && label != "--NOT SPECIFIED--")
                {
                    labels[faceId] = label;
                }
            }
        }

        string prefix = gender == 0 ? "S" : "A";
        for (int faceId = 0; faceId < faceCount; faceId++)
        {
            string name = $"{prefix}00_10_{faceId:00}_00.xx";
            if (Assets.Instance.ReadMember("jg2e01_00_00", name) is not null || Assets.Instance.ReadRegisteredMember("jg2e01_", name) is not null)
            {
                string label = labels.TryGetValue(faceId, out string? registeredLabel) ? $"{faceId}: {registeredLabel}" : $"Face {faceId:00}";
                var face = new Choice(faceId, label);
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

        var personalityNames = new Dictionary<int, string>();
        if (Assets.Instance.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst") is { } personalityTableBytes)
        {
            foreach (string line in Text.GetString(personalityTableBytes).Split('\n'))
            {
                var personalityColumns = line.TrimEnd('\r').Split('\t');
                if (personalityColumns.Length > PersonalityGenderColumn && int.TryParse(personalityColumns[0], out int personalityId) && int.TryParse(personalityColumns[PersonalityGenderColumn], out int sex) && sex == gender)
                {
                    personalityNames[personalityId] = personalityId < GameSettings.Personalities.Length ? GameSettings.Personalities[personalityId] : personalityColumns[PersonalityNameColumn];
                }
            }
        }

        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string pack in Assets.Instance.MemberPacks("jg2p05_", registry))
        {
            if (Assets.Instance.ReadMember(pack, registry) is { } registryBytes)
            {
                foreach (string line in Text.GetString(registryBytes).Split('\n'))
                {
                    var registryColumns = line.TrimEnd('\r').Split('\t');
                    if (registryColumns.Length > RegistryModelColumn && int.TryParse(registryColumns[RegistryIdColumn], out int registeredPersonalityId) && int.TryParse(registryColumns[RegistryGenderColumn], out int sex) && sex == gender &&
                        (registryColumns[RegistryModelColumn].StartsWith("a", StringComparison.Ordinal) || registryColumns[RegistryModelColumn].StartsWith("s", StringComparison.Ordinal)))
                    {
                        global::System.Collections.Generic.Dictionary<int, string> registeredPersonalityNames = personalityNames;
                        int registeredPersonalityKey = registeredPersonalityId;
                        string registeredPersonalityName = registeredPersonalityId < GameSettings.Personalities.Length ? GameSettings.Personalities[registeredPersonalityId] : $"Personality {registeredPersonalityId}";
                        registeredPersonalityNames.TryAdd(registeredPersonalityKey, registeredPersonalityName);
                    }
                }
            }
        }

        return PersonalityCache[gender] = personalityNames.OrderBy(
            personality => personality.Key)
            .Select(
                personality => new Choice(personality.Key, personality.Value))
            .ToList();
    }

    internal static List<Hair> Hairs(int hairKind)
    {
        CheckOwner();
        if (HairCache.TryGetValue(hairKind, out var cached))
        {
            return cached;
        }

        var hairStyles = new Dictionary<int, Hair>();
        string table = $"jg2e_00_02_{hairKind:00}_00.lst";
        if (Assets.Instance.ReadMember("jg2e00_00_00", table) is { } hairTableBytes)
        {
            var rows = Text.GetString(hairTableBytes).Split('\n');
            for (int tableRowIndex = 1; tableRowIndex < rows.Length && tableRowIndex <= HairRowCount; tableRowIndex++)
            {
                var columns = rows[tableRowIndex].TrimEnd('\r').Split('\t');
                if (columns.Length >= HairMinimumColumnCount && columns[HairModelColumn].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                {
                    int hairId = tableRowIndex - 1;
                    string name = $"Style {hairId:00}";
                    hairStyles[hairId] = new(
                        hairId,
                        name,
                        columns[HairArchiveColumn],
                        columns[HairModelColumn]);
                }
            }
        }
        const string registry = "jg2p_00_00_00_00.lst";
        global::Assets assets = Assets.Instance;
        string hairPackPrefix = $"jg2e02_{hairKind:00}_";
        foreach (string pack in assets.MemberPacks(hairPackPrefix, registry))
        {
            if (Assets.Instance.ReadMember(pack, registry) is not { } registryBytes)
            {
                continue;
            }

            foreach (string line in Text.GetString(registryBytes).Split('\n'))
            {
                var registryColumns = line.TrimEnd('\r').Split('\t');
                if (registryColumns.Length >= HairRegistryMinimumColumnCount && int.TryParse(registryColumns[RegistryIdColumn], out int registeredHairId) && registeredHairId is > 0 and <= MaximumHairId && registryColumns[RegistryModelColumn].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                {
                    global::System.Collections.Generic.Dictionary<int, global::CreatorCatalog.Hair> registeredHairStyles = hairStyles;
                    int registeredHairKey = registeredHairId;
                    int registeredHairIdArgument = registeredHairId;
                    string registeredHairName = $"Style {registeredHairId:00}";
                    global::CreatorCatalog.Hair registeredHair = new(
                        registeredHairIdArgument,
                        registeredHairName,
                        registryColumns[HairRegistryArchiveColumn],
                        registryColumns[RegistryModelColumn]);
                    registeredHairStyles.TryAdd(registeredHairKey, registeredHair);
                }
            }
        }
        // Slot zero is the native 'none' fallback when it has no registered mesh.
        var none = new Hair(
            0,
            "None",
            "",
            "");
        hairStyles.TryAdd(0, none);

        return HairCache[hairKind] = hairStyles.Values.OrderBy(
            h => h.Id).ToList();
    }
}
