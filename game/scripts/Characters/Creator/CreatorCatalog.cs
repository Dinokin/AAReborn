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
        internal bool HasHairModel { get; init; }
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
        string Model);
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding Text = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private static Assets? _assetsOwner;
    private static readonly Dictionary<int, List<Hair>> HairCache = [];
    private static readonly Dictionary<int, List<Choice>> FaceCache = [];

    private const string HairFieldPrefix = "hair";
    internal const string RightIrisField = "rightIrisTexture";

    internal static string ThumbnailField(string catalogField)
    {
        return catalogField == RightIrisField ? "eyeTexture" : catalogField;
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
            .Order(StringComparer.OrdinalIgnoreCase)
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
        foreach (var row in OriginalHairCatalog.Stock(OriginalHairCatalog.ReadStock(hairKind)))
            hairStyles[row.Id] = new(row.Id, $"Style {row.Id:00}", row.Model);

        foreach (var row in OriginalHairCatalog.Extensions(hairKind))
            hairStyles.TryAdd(row.Id, new(row.Id, $"Style {row.Id:00}", row.Model));

        // Slot zero is the native 'none' fallback when it has no registered mesh.
        var none = new Hair(
            0,
            "None",
            "");
        hairStyles.TryAdd(0, none);

        return HairCache[hairKind] = hairStyles.Values.OrderBy(
            h => h.Id).ToList();
    }
}
