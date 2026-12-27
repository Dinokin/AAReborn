using System.Text;
using System.Text.RegularExpressions;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Creator;

internal static class CreatorCatalog
{
    internal const string BodyTextureArchive = "jg2e03_00_00";
    internal const string HairHighlightField = "hairHighlight";
    internal const string RightIrisField = "rightIrisTexture";
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding Text = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    internal static readonly List<Choice> MaleSocks = [new(0, "None"), new(1, "Socks")];
    internal static readonly List<Choice> FemaleSocks = [new(0, "None"), new(1, "Knee socks"), new(2, "Short socks"), new(3, "Loose socks"), new(4, "Ankle socks"), new(OriginalLegSelection.IntegratedSockSelection, "Pantyhose")];
    internal static readonly List<Choice> FemaleShoes = [new(0, "0 - None"), new(1, "1 - Slippers"), new(2, "2 - Loafers"), new(3, "3 - Sneakers"), new(4, "4 - Pumps")];
    internal static readonly List<Choice> MaleShoes = FemaleShoes.GetRange(0, 4);
    internal static readonly List<Choice> SkirtLengths = [new(0, "Long"), new(1, "Short")];
    private static Assets? _assetsOwner;
    private static readonly Dictionary<int, List<Hair>> HairCache = [];
    private static readonly Dictionary<int, List<Choice>> FaceCache = [];
    private static readonly Dictionary<(int Gender, int Height, int Slot), List<Choice>> ClothingStatesCache = [];
    private static HashSet<string>? _modelNames;
    private static HashSet<string>? _textureNames;
    private static HashSet<string>? _packedBodyTextures;
    private static readonly Dictionary<string, SortedList<byte, SortedList<byte, string>>> NippleTextures = new(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> ModelNames => _modelNames ??= Assets.Instance.MemberNames("jg2e01_").ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> TextureNames => _textureNames ??= Assets.Instance.MemberNames("jg2e03_").Concat(Assets.Instance.DataFileNames("override/Global")).ToHashSet(StringComparer.OrdinalIgnoreCase);

    internal static string ThumbnailField(string catalogField) => catalogField == RightIrisField ? "eyeTexture" : catalogField;

    internal static bool IsBodyTexture(string field) => field is "tanType" or "nippleType" or "nippleColor" or "pubicShape" or "mosaic";

    internal static List<Choice> BodyChoices(string field, CreatorDocument document, OriginalSkinTextures skin)
    {
        CheckOwner();
        var choices = new List<Choice>();
        bool male = document.Gender == 0;
        RosterCard.CreatorCardField definition = CreatorDocument.FieldsByKey[field];
        int last = field == "tanType" ? Math.Min(byte.MaxValue, skin.TanSlots - 1) : definition.Maximum;
        HashSet<string> names = field == "tanType" ? TextureNames : _packedBodyTextures ??= Assets.Instance.PackedMemberNames(BodyTextureArchive).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (field is "nippleType" or "nippleColor")
        {
            string? pattern = skin.TexturePattern("tikubi_00");

            if (pattern is null)
                return choices;

            SortedList<byte, SortedList<byte, string>> types = NippleTexturesFor(pattern, names);

            if (field == "nippleType")
            {
                var selectedColor = (byte)document.Get("nippleColor");

                foreach ((byte type, SortedList<byte, string> colors) in types)
                {
                    byte color = selectedColor;

                    if (!colors.TryGetValue(color, out string? texture))
                    {
                        color = colors.Keys[0];
                        texture = colors.Values[0];
                    }

                    choices.Add(new Choice(type, $"{definition.Label} {type:00}")
                    {
                        FileName = texture,
                        NippleColor = color
                    });
                }
            }
            else if (types.TryGetValue(male ? (byte)0 : (byte)document.Get("nippleType"), out SortedList<byte, string>? colors))
            {
                foreach ((byte color, string texture) in colors)
                {
                    choices.Add(new Choice(color, $"{definition.Label} {color:00}")
                    {
                        FileName = texture
                    });
                }
            }

            return choices;
        }

        int? noPatternSlot = null;

        for (var slot = 0; slot <= last; slot++)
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
                choices.Add(new Choice(slot, $"{definition.Label} {slot:00}")
                {
                    FileName = name
                });
            }
        }

        if (noPatternSlot is { } emptySlot)
            choices.Add(new Choice(emptySlot, "No pattern")
            {
                IsEmpty = true
            });

        return choices;
    }

    private static SortedList<byte, SortedList<byte, string>> NippleTexturesFor(string pattern, HashSet<string> members)
    {
        if (NippleTextures.TryGetValue(pattern, out SortedList<byte, SortedList<byte, string>>? types))
            return types;

        types = [];
        NippleTextures.Add(pattern, types);
        string[] parts = pattern.Split("%02d", 3);
        const string slot = "([0-9]{2}|[1-9][0-9]{2})";
        var matcher = new Regex("\\A" + string.Join(slot, parts.Select(Regex.Escape)) + "\\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        foreach (string member in members)
        {
            Match match = matcher.Match(member);

            if (!match.Success)
                continue;

            byte type = 0;
            byte color = 0;

            if (parts.Length > 1 && !byte.TryParse(match.Groups[1].ValueSpan, out type))
                continue;

            if (parts.Length > 2 && !byte.TryParse(match.Groups[2].ValueSpan, out color))
                continue;

            if (!types.TryGetValue(type, out SortedList<byte, string>? colors))
                types.Add(type, colors = []);

            colors.Add(color, member);
        }

        return types;
    }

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

    internal static List<Choice> Faces(int gender)
    {
        CheckOwner();

        if (FaceCache.TryGetValue(gender, out List<Choice>? cached))
            return cached;

        const int faceCount = 256;
        var faces = new List<Choice>();
        var labels = new Dictionary<int, string>();

        if (Assets.Instance.ReadFaceNames() is { } names)
            foreach (string line in Text.GetString(names).Split('\n'))
            {
                int colon = line.IndexOf(':');

                if (colon < 0)
                    continue;

                string idText = line[..colon].Trim();

                if (!int.TryParse(idText, out int faceId))
                    continue;

                string label = line[(colon + 1)..].Trim();

                if (label.Length > 0 && label != "--NOT SPECIFIED--")
                    labels[faceId] = label;
            }

        string prefix = gender == 0 ? "S" : "A";

        for (var faceId = 0; faceId < faceCount; faceId++)
        {
            var name = $"{prefix}00_10_{faceId:00}_00.xx";

            if (ModelNames.Contains(name))
            {
                string label = labels.TryGetValue(faceId, out string? registeredLabel) ? $"{faceId}: {registeredLabel}" : $"Face {faceId:00}";
                var face = new Choice(faceId, label);
                faces.Add(face);
            }
        }

        return FaceCache[gender] = faces;
    }

    internal static List<Choice> PackedFaceChoices(string field, int gender)
    {
        CheckOwner();
        HashSet<string> names = field == "glasses" ? ModelNames : TextureNames;
        string label = CreatorDocument.FieldsByKey[field].Label;
        var choices = new List<Choice>();

        for (var slot = 0; slot <= byte.MaxValue; slot++)
        {
            if (field == "glasses" && slot == 0)
            {
                choices.Add(new Choice(0, "None")
                {
                    IsEmpty = true
                });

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
                choices.Add(new Choice(slot, $"{label} {slot:00}"));
        }

        return choices;
    }

    internal static Dictionary<string, SortedSet<int>> ReadFaceSlots(int gender, int face, CardModelOverrides? overrides)
    {
        string prefix = gender == 0 ? "S00" : "A00";
        var modelName = $"{prefix}_10_{face:D2}_00.xx";
        var slots = new Dictionary<string, SortedSet<int>>();

        if (CharacterModel.ReadModelBytes("jg2e01_00_00", modelName, "jg2e01_", overrides) is { } bytes)
        {
            XxModel model = CharacterModel.ParseModel(modelName, bytes, overrides);
            string framePrefix = prefix + "_O_";

            foreach (XxFrame frame in CharacterModel.Frames(model.Root))
            {
                if (frame.Surfaces.Length != 0 && frame.Name.StartsWith(framePrefix, StringComparison.Ordinal) && CharacterModel.NumberedFaceLayer(frame.Name.AsSpan(framePrefix.Length)) is { } layer)
                    Add(layer.Field, layer.Id);
            }
        }

        if (CharacterModel.ReadModelBytes("jg2e01_00_00", Path.ChangeExtension(modelName, ".xa"), "jg2e01_", overrides) is { } motion)
        {
            using BinaryReader? reader = XaAppearance.Open(motion);

            if (reader is not null)
                foreach (XaAppearance.MorphTrack track in XaAppearance.ReadMorphTracks(reader))
                {
                    if ((CharacterMorphMode)track.Mode == CharacterMorphMode.Brows)
                        foreach (KeyValuePair<int, string> reference in track.References)
                        {
                            int id = reference.Key / CharacterAppearanceMotion.BrowStyleKeySpan;

                            if (reference.Key >= 0 && id <= byte.MaxValue && track.Keys.ContainsKey(reference.Value))
                                Add("eyebrow", id);
                        }
                }
        }

        return slots;

        void Add(string field, int slot)
        {
            if (!slots.TryGetValue(field, out SortedSet<int>? ids))
                slots.Add(field, ids = []);

            ids.Add(slot);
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