using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;

namespace AAReborn.Characters.Creator;

internal static partial class CreatorCatalog
{
    internal readonly record struct Choice(int Id, string Name)
    {
        internal string? FileName
        {
            get;
            init;
        }
        internal CharacterEmbeddedAsset? EmbeddedTexture
        {
            get; init;
        }
    }

    internal sealed record Hair(
        int Id,
        string Name,
        string Archive,
        string Model);
    private const int ShiftJisCodePage = 932;
    private const int HairModelColumn = 2;
    private const int HairArchiveColumn = 1;
    private const int HairMinimumColumnCount = 4;
    private const int HairRegistryMinimumColumnCount = 10;
    private const int RegistryIdColumn = 1;
    private const int HairRegistryArchiveColumn = 5;
    private const int RegistryModelColumn = 6;
    private const int MaximumHairId = 255;
    private const int HairRowCount = 256;
    private static readonly Encoding Text = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private static Assets? _assetsOwner;
    private static readonly Dictionary<int, List<Hair>> HairCache = [];
    private static readonly Dictionary<int, List<Choice>> FaceCache = [];

    private const string HairFieldPrefix = "hair";
    internal const string RightIrisField = "rightIrisTexture";

    internal static string ThumbnailField(string catalogField)
    {
        return catalogField == CreatorCatalog.RightIrisField ? "eyeTexture" : catalogField;
    }

    internal static bool IsPattern(string catalogField)
    {
        return catalogField is "skirtPattern" or "underwearPattern";
    }

    internal static int? HairPart(string field)
    {
        if (!field.StartsWith(HairFieldPrefix, StringComparison.Ordinal))
            return null;

        return int.Parse(field[HairFieldPrefix.Length..]);
    }

    internal static ExternalTextureKind? EyeTextureKind(string field)
    {
        return field switch
        {
            "eyeTexture" => ExternalTextureKind.LeftEye,
            RightIrisField => ExternalTextureKind.RightEye,
            "eyeHighlight" => ExternalTextureKind.Highlight,
            _ => null
        };
    }

    internal static List<string> EyeTextures(bool highlight)
    {
        string directory = highlight ? "texture/hilight" : CharacterExternalTextures.IrisDirectory;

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
        var choices = new List<Choice>();
        foreach (var personality in Assets.Instance.Personalities.Entries)
            if (personality.Gender == gender)
                choices.Add(new(personality.Id, personality.DisplayName));

        return choices;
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
        global::AAReborn.AssetLoading.Assets assets = Assets.Instance;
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
                    global::System.Collections.Generic.Dictionary<int, global::AAReborn.Characters.Creator.CreatorCatalog.Hair> registeredHairStyles = hairStyles;
                    int registeredHairKey = registeredHairId;
                    int registeredHairIdArgument = registeredHairId;
                    string registeredHairName = $"Style {registeredHairId:00}";
                    global::AAReborn.Characters.Creator.CreatorCatalog.Hair registeredHair = new(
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
