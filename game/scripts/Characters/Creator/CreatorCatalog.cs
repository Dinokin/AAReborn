using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Characters.Personalities;

namespace AAReborn.Characters.Creator;

internal static partial class CreatorCatalog
{
    internal const string HairHighlightField = "hairHighlight";
    internal const string RightIrisField = "rightIrisTexture";

    internal static readonly List<Choice> MaleSocks =
    [
        new(0, "None"),
        new(1, "Socks")
    ];

    internal static readonly List<Choice> FemaleSocks =
    [
        new(0, "None"),
        new(1, "Knee socks"),
        new(2, "Short socks"),
        new(3, "Loose socks"),
        new(4, "Ankle socks"),
        new(OriginalLegSelection.IntegratedSockSelection, "Pantyhose")
    ];

    internal static readonly List<Choice> FemaleShoes =
    [
        new(0, "0 - None"),
        new(1, "1 - Slippers"),
        new(2, "2 - Loafers"),
        new(3, "3 - Sneakers"),
        new(4, "4 - Pumps")
    ];

    internal static readonly List<Choice> MaleShoes = FemaleShoes.GetRange(0, 4);

    internal static readonly List<Choice> SkirtLengths =
    [
        new(0, "Long"),
        new(1, "Short")
    ];

    private static Assets? _assetsOwner;
    private static readonly Dictionary<int, List<Hair>> HairCache = [];
    private static readonly Dictionary<(int Gender, int Height, int Slot), List<Choice>> ClothingStatesCache = [];
    private static HashSet<string>? _textureNames;

    private static HashSet<string> TextureNames => _textureNames ??= Assets.Instance.MemberNames("jg2e03_").Concat(Assets.Instance.DataFileNames("override/Global")).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static bool IsPattern(string catalogField) => catalogField is "skirtPattern" or "underwearPattern";

    internal static int? HairPart(string field)
    {
        return field switch
        {
            "hair0" => 0,
            "hair1" => 1,
            "hair2" => 2,
            "hair3" => 3,
            _ => null
        };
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

    private static void CheckOwner()
    {
        if (ReferenceEquals(_assetsOwner, Assets.Instance))
            return;

        _assetsOwner = Assets.Instance;
        HairCache.Clear();
        FaceCache.Clear();
        ClothingStatesCache.Clear();
        _modelNames = null;
        _textureNames = null;
        _packedBodyTextures = null;
        NippleTextures.Clear();
    }

    internal static List<OriginalWardrobeCatalog.Style> OutfitStyles(int gender) => OriginalWardrobeCatalog.Styles(gender, Assets.Instance.ReadMember, Assets.Instance.MemberPacks);

    internal static List<Choice> ClothingStates(CreatorDocument document, WardrobeSlot outfit) => ClothingStates(document, document.Wardrobe[(int)outfit]);

    internal static List<Choice> ClothingStates(CreatorDocument document, WardrobeOutfit selected)
    {
        CheckOwner();
        string heightKey = document.Gender == 0 ? "maleHeight" : "height";
        var bodyType = (int)document.Get(heightKey);
        int slot = selected.Style;
        (int Gender, int bodyType, int slot) outfitKey = (document.Gender, bodyType, slot);

        if (ClothingStatesCache.TryGetValue(outfitKey, out List<Choice>? cached))
            return cached;

        var clothingStates = new List<Choice>(4)
        {
            new((int)ClothingPreviewState.Dressed, "Dressed")
        };

        string prefix = document.Gender == 0 ? "S00" : "A00";

        AddAvailable(ClothingPreviewState.PartlyUndressed, "Partly undressed");
        AddAvailable(ClothingPreviewState.Underwear, "Underwear");
        clothingStates.Add(new Choice((int)ClothingPreviewState.Naked, "Naked"));
        ClothingStatesCache.Add(outfitKey, clothingStates);

        return clothingStates;

        void AddAvailable(ClothingPreviewState state, string label)
        {
            var file = $"{prefix}_{slot:00}_{bodyType:00}_{(int)state:00}.xx";

            Assets assets = Assets.Instance;
            const string stock = "jg2p01_00_00";

            if (assets.ReadSharedMember(stock, file, true) is null)
            {
                foreach (string pack in assets.MemberPacks("jg2p01_", file))
                {
                    if (pack.Equals(stock, StringComparison.OrdinalIgnoreCase) || assets.ReadSharedMember(pack, file, true) is null)
                        continue;

                    clothingStates.Add(new Choice((int)state, label));

                    break;
                }

                return;
            }

            clothingStates.Add(new Choice((int)state, label));
        }
    }

    internal static List<Choice> Personalities(int gender)
    {
        var choices = new List<Choice>();

        foreach (OriginalPersonality personality in Assets.Instance.Personalities.Entries)
        {
            if (personality.Gender == gender)
                choices.Add(new Choice(personality.Id, personality.DisplayName));
        }

        return choices;
    }

    internal static List<Hair> Hairs(int hairKind)
    {
        CheckOwner();

        if (HairCache.TryGetValue(hairKind, out List<Hair>? cached))
            return cached;

        var hairStyles = new Dictionary<int, Hair>();

        foreach (OriginalHairCatalog.Row row in OriginalHairCatalog.Stock(OriginalHairCatalog.ReadStock(hairKind)))
            hairStyles[row.Id] = new Hair(row.Id, $"Style {row.Id:00}", row.Model);

        foreach (OriginalHairCatalog.Row row in OriginalHairCatalog.Extensions(hairKind))
            hairStyles.TryAdd(row.Id, new Hair(row.Id, $"Style {row.Id:00}", row.Model));

        // Slot zero is the native 'none' fallback when it has no registered mesh.
        var none = new Hair(0, "None", "");
        hairStyles.TryAdd(0, none);

        return HairCache[hairKind] = hairStyles.Values.OrderBy(h => h.Id).ToList();
    }

    internal readonly record struct TanMask(string Path, CharacterEmbeddedAsset? Embedded);

    internal readonly record struct Choice(int Id, string Name)
    {
        internal byte? NippleColor { get; init; }
        internal TanMask[]? TanMasks { get; init; }
        internal int FaceSlot { get; init; }
        internal bool IsEmpty { get; init; }
        internal bool HasHairModel { get; init; }

        internal string? FileName { get; init; }

        internal CharacterEmbeddedAsset? EmbeddedTexture { get; init; }
    }

    internal sealed record Hair(int Id, string Name, string Model);
}