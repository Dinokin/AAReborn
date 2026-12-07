using System.Text;
using System.Text.RegularExpressions;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Textures;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Creator;

internal static partial class CreatorCatalog
{
    internal const string BodyTextureArchive = "jg2e03_00_00";
    internal const string SkinDecalField = "skinDecal";
    internal const string HairHighlightField = "hairHighlight";
    internal const string RightIrisField = "rightIrisTexture";
    internal readonly record struct TanMask(string Path, CharacterEmbeddedAsset? Embedded);
    internal readonly record struct Choice(int Id, string Name)
    {
        internal byte? NippleColor { get; init; }
        internal TanMask[]? TanMasks { get; init; }
        internal int FaceSlot { get; init; }
        internal bool IsEmpty { get; init; }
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
    private static readonly Dictionary<(int Gender, int Height, int Slot), List<Choice>> ClothingStatesCache = [];
    private static HashSet<string>? _modelNames;
    private static HashSet<string>? _textureNames;
    private static HashSet<string>? _packedBodyTextures;
    private static readonly Dictionary<string, SortedList<byte, SortedList<byte, string>>> NippleTextures = new(StringComparer.OrdinalIgnoreCase);

    internal static string ThumbnailField(string catalogField)
    {
        return catalogField == RightIrisField ? "eyeTexture" : catalogField;
    }

    internal static bool IsBodyTexture(string field)
    {
        return field is "tanType" or "nippleType" or "nippleColor" or "pubicShape" or "mosaic";
    }

    internal static List<Choice> BodyChoices(string field, CreatorDocument document, OriginalSkinTextures skin)
    {
        CheckOwner();
        var choices = new List<Choice>();
        bool male = document.Gender == 0;
        var definition = CreatorDocument.FieldsByKey[field];
        int last = field == "tanType" ? Math.Min(byte.MaxValue, skin.TanSlots - 1) : (int)definition.Maximum;
        var names = field == "tanType" ? TextureNames : _packedBodyTextures ??= Assets.Instance.PackedMemberNames(BodyTextureArchive).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (field is "nippleType" or "nippleColor")
        {
            var pattern = skin.TexturePattern("tikubi_00");
            if (pattern is null)
                return choices;

            var types = NippleTexturesFor(pattern, names);
            if (field == "nippleType")
            {
                byte selectedColor = (byte)document.Get("nippleColor");
                foreach (var (type, colors) in types)
                {
                    byte color = selectedColor;
                    if (!colors.TryGetValue(color, out var texture))
                    {
                        color = colors.Keys[0];
                        texture = colors.Values[0];
                    }
                    choices.Add(new(type, $"{definition.Label} {type:00}") { FileName = texture, NippleColor = color });
                }
            }
            else if (types.TryGetValue(male ? (byte)0 : (byte)document.Get("nippleType"), out var colors))
            {
                foreach (var (color, texture) in colors)
                    choices.Add(new(color, $"{definition.Label} {color:00}") { FileName = texture });
            }

            return choices;
        }

        int? noPatternSlot = null;
        for (int slot = 0; slot <= last; slot++)
        {
            string? name = field switch
            {
                "tanType" => skin.Tan("body_00", slot) ?? skin.Tan("kao", slot) ?? skin.Tan("ude_00", slot),
                "pubicShape" => $"{(male ? "S00" : "A00")}_02_00_00_{slot:D2}.tga",
                "mosaic" => $"AS00_03_00_{slot:D2}_00.tga",
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };
            if (name is not null && !names.Contains(name))
            {
                name = field == "mosaic" ? Path.ChangeExtension(name, ".bmp") : null;
                if (name is not null && !names.Contains(name))
                    name = null;
            }
            if (name is null && field == "tanType")
            {
                if (!noPatternSlot.HasValue || slot == document.Get(field))
                    noPatternSlot = slot;
            }
            else if (name is not null)
            {
                choices.Add(new(slot, $"{definition.Label} {slot:00}") { FileName = name });
            }
        }

        if (noPatternSlot is { } emptySlot)
            choices.Add(new(emptySlot, "No pattern") { IsEmpty = true });

        return choices;
    }

    private static SortedList<byte, SortedList<byte, string>> NippleTexturesFor(string pattern, HashSet<string> members)
    {
        if (NippleTextures.TryGetValue(pattern, out var types))
            return types;

        types = [];
        NippleTextures.Add(pattern, types);
        var parts = pattern.Split("%02d", 3, StringSplitOptions.None);
        const string slot = "([0-9]{2}|[1-9][0-9]{2})";
        var matcher = new Regex("\\A" + string.Join(slot, parts.Select(Regex.Escape)) + "\\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (string member in members)
        {
            var match = matcher.Match(member);
            if (!match.Success)
                continue;

            byte type = 0;
            byte color = 0;
            if (parts.Length > 1 && !byte.TryParse(match.Groups[1].ValueSpan, out type))
                continue;
            if (parts.Length > 2 && !byte.TryParse(match.Groups[2].ValueSpan, out color))
                continue;

            if (!types.TryGetValue(type, out var colors))
                types.Add(type, colors = []);
            colors.Add(color, member);
        }

        return types;
    }

    internal static bool IsPattern(string catalogField)
    {
        return catalogField is "skirtPattern" or "underwearPattern";
    }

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

    internal static List<string> EyeTextures(bool highlight)
    {
        string directory = highlight ? "texture/hilight" : CharacterExternalTextures.IrisDirectory;

        return Assets.Instance.DataFileNames(directory)
            .Where(CharacterTextureFormat.IsSupported)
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
        ClothingStatesCache.Clear();
        _modelNames = null;
        _textureNames = null;
        _packedBodyTextures = null;
        NippleTextures.Clear();
    }

    internal static List<Choice> ClothingStates(CreatorDocument document, WardrobeSlot outfit)
    {
        CheckOwner();
        string heightKey = document.Gender == 0 ? "maleHeight" : "height";
        int bodyType = (int)document.Get(heightKey);
        int slot = document.Wardrobe[(int)outfit].Style;
        var outfitKey = (document.Gender, bodyType, slot);
        if (ClothingStatesCache.TryGetValue(outfitKey, out var cached))
            return cached;

        var clothingStates = new List<Choice>(4)
        {
            new((int)ClothingPreviewState.Dressed, "Dressed")
        };
        string prefix = document.Gender == 0 ? "S00" : "A00";

        AddAvailable(ClothingPreviewState.PartlyUndressed, "Partly undressed");
        AddAvailable(ClothingPreviewState.Underwear, "Underwear");
        clothingStates.Add(new((int)ClothingPreviewState.Naked, "Naked"));
        ClothingStatesCache.Add(outfitKey, clothingStates);

        return clothingStates;

        void AddAvailable(ClothingPreviewState state, string label)
        {
            string file = $"{prefix}_{slot:00}_{bodyType:00}_{(int)state:00}.xx";
            if (Assets.Instance.ReadMember("jg2p01_00_00", file, optional: true) is not null || Assets.Instance.ReadRegisteredMember("jg2p01_", file, optional: true) is not null)
                clothingStates.Add(new((int)state, label));
        }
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
            if (ModelNames.Contains(name))
            {
                string label = labels.TryGetValue(faceId, out string? registeredLabel) ? $"{faceId}: {registeredLabel}" : $"Face {faceId:00}";
                var face = new Choice(faceId, label);
                faces.Add(face);
            }
        }

        return FaceCache[gender] = faces;
    }

    private static HashSet<string> ModelNames => _modelNames ??= Assets.Instance.MemberNames("jg2e01_").ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> TextureNames => _textureNames ??= Assets.Instance.MemberNames("jg2e03_")
        .Concat(Assets.Instance.DataFileNames("override/Global")).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static List<Choice> PackedFaceChoices(string field, int gender)
    {
        CheckOwner();
        var names = field == "glasses" ? ModelNames : TextureNames;
        string label = CreatorDocument.FieldsByKey[field].Label;
        var choices = new List<Choice>();
        for (int slot = 0; slot <= byte.MaxValue; slot++)
        {
            if (field == "glasses" && slot == 0)
            {
                choices.Add(new(0, "None") { IsEmpty = true });
                continue;
            }

            string member = field switch
            {
                "glasses" => $"AS00_3{slot - 1}_00_00.xx",
                "eyeTexture" => CharacterExternalTextures.StockIrisFile(gender, slot),
                "lipColor" => $"A00_14_00_00_{slot:D2}.tga",
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            };
            if (names.Contains(member))
                choices.Add(new(slot, $"{label} {slot:00}"));
        }

        return choices;
    }

    internal static Dictionary<string, SortedSet<int>> ReadFaceSlots(int gender, int face, CardModelOverrides? overrides)
    {
        string prefix = gender == 0 ? "S00" : "A00";
        string modelName = $"{prefix}_10_{face:D2}_00.xx";
        var slots = new Dictionary<string, SortedSet<int>>();
        if (CharacterModel.ReadModelBytes("jg2e01_00_00", modelName, "jg2e01_", overrides) is { } bytes)
        {
            var model = CharacterModel.ParseModel(modelName, bytes, overrides);
            string framePrefix = prefix + "_O_";
            foreach (var frame in CharacterModel.Frames(model.Root))
                if (frame.Surfaces.Length != 0 && frame.Name.StartsWith(framePrefix, StringComparison.Ordinal) &&
                    CharacterModel.NumberedFaceLayer(frame.Name.AsSpan(framePrefix.Length)) is { } layer)
                    Add(layer.Field, layer.Id);
        }

        if (CharacterModel.ReadModelBytes("jg2e01_00_00", Path.ChangeExtension(modelName, ".xa"), "jg2e01_", overrides) is { } motion)
        {
            using var reader = XaAppearance.Open(motion);
            if (reader is not null)
                foreach (var track in XaAppearance.ReadMorphTracks(reader))
                    if ((CharacterMorphMode)track.Mode == CharacterMorphMode.Brows)
                        foreach (var reference in track.References)
                        {
                            int id = reference.Key / CharacterAppearanceMotion.BrowStyleKeySpan;
                            if (reference.Key >= 0 && id <= byte.MaxValue && track.Keys.ContainsKey(reference.Value))
                                Add("eyebrow", id);
                        }
        }

        return slots;

        void Add(string field, int slot)
        {
            if (!slots.TryGetValue(field, out var ids))
                slots.Add(field, ids = []);
            ids.Add(slot);
        }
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
