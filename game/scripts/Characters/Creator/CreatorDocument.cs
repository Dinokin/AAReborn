using Godot;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

// Named editor values are authoritative. The imported card retains fields and
// AAU metadata that the editor does not yet expose.
internal sealed partial class CreatorDocument
{
    private const int MaximumStatisticTier = 4;
    private const uint StatisticRankBandSize = 100;
    private const uint MaximumMaleBodyType = 3;
    private const byte MaleSwimsuitIndoorShoes = 3;
    private const int BlankPreviewDimension = 1;
    private const int TraitSlots = 38;
    private const int DefaultTanOpacity = 10;
    private const int SliderMaximum = 100;
    private const uint SliderDefault = 50;
    private const string PersonalityField = "personality";

    private sealed record FaceParts(CreatorLook Look, CharacterAppearanceSettings? Appearance, int Face, Dictionary<string, SortedSet<int>> Slots);
    private FaceParts? _faceParts;

    internal List<CreatorCatalog.Choice> FacePartChoices(string field)
    {
        int face = (int)Get("face");
        if (_faceParts is null || !ReferenceEquals(_faceParts.Look, CurrentLook) || _faceParts.Face != face || !ReferenceEquals(_faceParts.Appearance, Appearance))
        {
            var overrides = CardModelOverrides.FromMember(ToMember());
            _faceParts = new(CurrentLook, Appearance, face, CreatorCatalog.ReadFaceSlots(Gender, face, overrides));
        }

        var choices = new List<CreatorCatalog.Choice>();
        _faceParts.Slots.TryGetValue(field, out var ids);
        if (field is "eyelid" or "upperLash" or "lowerLash" && ids?.Contains(0) != true)
            choices.Add(new(0, "None") { IsEmpty = true });
        if (ids is not null)
        {
            string label = FieldsByKey[field].Label;
            foreach (int id in ids)
                choices.Add(new(id, $"{label} {id:00}") { FaceSlot = face });
        }

        return choices;
    }

    public string Id
    {
        get;
        set;
    } = Guid.NewGuid().ToString("N");
    public string Family
    {
        get;
        set;
    } = "";
    public string Given
    {
        get;
        set;
    } = "";
    public string AuthorName { get; set; } = "";
    public string Description
    {
        get;
        set;
    } = "";
    public int Gender => CurrentLook.Gender;
    public byte[] ImportedCard => _defaultLook.Card;
    internal CoverStyle CoverStyle { get; set; } = CoverStyle.Default;
    public byte[] Cover { get; set; } = [];
    public byte[] Portrait
    {
        get;
        set;
    } = [];
    public WardrobeOutfit[] Wardrobe => CurrentLook.Wardrobe;
    internal int Personality
    {
        get => (int)Get(PersonalityField);
    }

    internal static readonly (int Index, string Label)[] Traits =
    [
        (0,"Easygoing"),(1,"Affable"),(2,"Bad with guys"),(3,"Bad with girls"),(4,"Charming"),(5,"Tsundere"),
        (6,"Chivalrous"),(7,"Trendy"),(8,"Obedient"),(9,"Positive"),(10,"Shy"),(11,"Jealous"),(12,"Melancholic"),
        (14,"Serious"),(15,"Calm"),(16,"Impulsive"),(17,"Absentminded"),(18,"Violent"),(19,"Passive"),
        (20,"Meddlesome"),(21,"Class president"),(22,"Chatty"),(23,"Always hungry"),(24,"Romantic"),
        (25,"Singleminded"),(26,"Indecisive"),(27,"Competitive"),(28,"Scheming"),(29,"Diligent"),
        (30,"Wild"),(32,"Sweaty"),(33,"Evil"),(34,"Deaf"),(37,"Lucky")
    ];
    // Disk offsets verified against card-v103-layout.csv and CharacterData.h.
    internal static readonly RosterCard.CreatorCardField[] Fields =
    [
        new(
            PersonalityField,
            "Personality",
            OriginalCardFields.PersonalityField,
            int.MaxValue),
        new(
            "maleHeight",
            "Body type",
            OriginalCardFields.MaleHeight,
            3), new(
                "height",
                "Height",
                OriginalCardFields.Height,
                2),
        new(
            "figure",
            "Build",
            OriginalCardFields.Figure,
            2), new("headSize", "Head size", OriginalCardFields.HeadSize),
        new("headLength", "Head length", OriginalCardFields.HeadLength), new("waist", "Waist", OriginalCardFields.Waist),
        new("chestSize", "Chest size", OriginalCardFields.ChestSize), new("areolaSize", "Areola size", OriginalCardFields.AreolaSize), new(
            "chestShape",
            "Chest shape",
            OriginalCardFields.ChestShape,
            3),
        new("chestRoundness", "Chest roundness", OriginalCardFields.ChestRoundness), new("chestDirection", "Chest direction", OriginalCardFields.ChestDirection),
        new("chestHeight", "Chest height", OriginalCardFields.ChestHeight), new("chestSpacing", "Chest spacing", OriginalCardFields.ChestSpacing),
        new("chestDepth", "Chest depth", OriginalCardFields.ChestDepth), new(
            "chestSoftness",
            "Chest softness",
            OriginalCardFields.ChestSoftness,
            2),
        new(
            "skinColor",
            "Skin color",
            OriginalCardFields.SkinColor,
            int.MaxValue),
        new(
            "pubicShape",
            "Pubic hair shape",
            OriginalCardFields.PubicShape,
            byte.MaxValue), new("pubicOpacity", "Pubic hair opacity", OriginalCardFields.PubicOpacity),
        new(
            "pubicColor",
            "Pubic hair color",
            OriginalCardFields.PubicColor,
            int.MaxValue),
        new(
            "nippleType",
            "Nipple type",
            OriginalCardFields.NippleType,
            byte.MaxValue), new(
                "nippleColor",
                "Nipple color",
                OriginalCardFields.NippleColor,
                byte.MaxValue),
        new("nippleOpacity", "Nipple opacity", OriginalCardFields.NippleOpacity),
        new(
            "tanType",
            "Tan pattern",
            OriginalCardFields.TanType,
            byte.MaxValue),
        new("tanOpacity", "Tan strength", OriginalCardFields.TanOpacity),
        new(
            "mosaic",
            "Mosaic texture",
            OriginalCardFields.Mosaic,
            byte.MaxValue),
        new(
            "face",
            "Face",
            OriginalCardFields.Face,
            255), new("eyeWidth", "Eye width", OriginalCardFields.EyeWidth),
        new("eyeHeight", "Eye height", OriginalCardFields.EyeHeight), new("eyePosition", "Eye position", OriginalCardFields.EyePosition),
        new("eyeSpacing", "Eye spacing", OriginalCardFields.EyeSpacing), new("eyeAngle", "Eye angle", OriginalCardFields.EyeAngle),
        new(
            "irisShape",
            "Iris shape",
            OriginalCardFields.IrisShape,
            255), new("irisWidth", "Iris width", OriginalCardFields.IrisWidth),
        new("irisHeight", "Iris height", OriginalCardFields.IrisHeight), new("irisPosition", "Iris position", OriginalCardFields.IrisPosition),
        new(
            "eyeTexture",
            "Eye texture",
            OriginalCardFields.EyeTexture,
            255), new(
                "eyeHighlight",
                "Eye highlight",
                OriginalCardFields.EyeHighlight,
                255),
        new(
            "eyebrow",
            "Eyebrows",
            OriginalCardFields.Eyebrow,
            255), new("eyebrowAngle", "Eyebrow angle", OriginalCardFields.EyebrowAngle),
        new(
            "eyebrowColor",
            "Eyebrow color",
            OriginalCardFields.EyebrowColor,
            int.MaxValue),
        new(
            "leftEyeColor",
            "Left eye color",
            OriginalCardFields.LeftEyeColor,
            int.MaxValue),
        new(
            "rightEyeColor",
            "Right eye color",
            OriginalCardFields.RightEyeColor,
            int.MaxValue),
        new(
            "eyelid",
            "Eyelids",
            OriginalCardFields.Eyelid,
            byte.MaxValue), new(
                "upperLash",
                "Upper lashes",
                OriginalCardFields.UpperLash,
                byte.MaxValue),
        new(
            "lowerLash",
            "Lower lashes",
            OriginalCardFields.LowerLash,
            byte.MaxValue),
        new(
            "mole0",
            "Upper left mole",
            OriginalCardFields.Mole0,
            1), new(
                "mole1",
                "Upper right mole",
                OriginalCardFields.Mole1,
                1),
        new(
            "mole2",
            "Lower left mole",
            OriginalCardFields.Mole2,
            1), new(
                "mole3",
                "Lower right mole",
                OriginalCardFields.Mole3,
                1),
        new(
            "lipColor",
            "Lip color",
            OriginalCardFields.LipColor,
            byte.MaxValue), new("lipOpacity", "Lip opacity", OriginalCardFields.LipOpacity),
        new(
            "glasses",
            "Glasses",
            OriginalCardFields.Glasses,
            255), new(
                "glassesColor",
                "Glasses color",
                OriginalCardFields.GlassesColor,
                int.MaxValue),
        new(
            "hair0",
            "Front",
            OriginalCardFields.Hair0,
            int.MaxValue), new(
                "hair1",
                "Sides",
                OriginalCardFields.Hair1,
                int.MaxValue),
        new(
            "hair2",
            "Back",
            OriginalCardFields.Hair2,
            int.MaxValue), new(
                "hair3",
                "Extensions",
                OriginalCardFields.Hair3,
                int.MaxValue),
        new("hairAdjust0", "Adjustment", OriginalCardFields.HairAdjust0), new("hairAdjust1", "Adjustment", OriginalCardFields.HairAdjust1),
        new("hairAdjust2", "Adjustment", OriginalCardFields.HairAdjust2), new("hairAdjust3", "Adjustment", OriginalCardFields.HairAdjust3),
        new(
            "hairFlip0",
            "Flip",
            OriginalCardFields.HairFlip0,
            1), new(
                "hairFlip1",
                "Flip",
                OriginalCardFields.HairFlip1,
                1),
        new(
            "hairFlip2",
            "Flip",
            OriginalCardFields.HairFlip2,
            1), new(
                "hairFlip3",
                "Flip",
                OriginalCardFields.HairFlip3,
                1),
        new(
            "hairColor",
            "Hair color",
            OriginalCardFields.HairColor,
            int.MaxValue),
        new(
            "sociability",
            "Sociability",
            OriginalCardFields.Sociability,
            4),
        new(
            "virtue",
            "Virtue",
            OriginalCardFields.Virtue,
            4), new(
                "orientation",
                "Orientation",
                OriginalCardFields.Orientation,
                4),
        new(
            "fightingStyle",
            "Fighting style",
            OriginalCardFields.FightingStyle,
            2), new(
                "voicePitch",
                "Voice pitch",
                OriginalCardFields.VoicePitch,
                4),
        new(
            "intelligence",
            "Intelligence",
            OriginalCardFields.Intelligence,
            4), new(
                "intelligenceRank",
                "Intelligence rank",
                OriginalCardFields.IntelligenceRank,
                8),
        new(
            "intelligenceValue",
            "Intelligence value",
            OriginalCardFields.IntelligenceValue,
            999),
        new(
            "strength",
            "Strength",
            OriginalCardFields.Strength,
            5), new(
                "strengthRank",
                "Strength rank",
                OriginalCardFields.StrengthRank,
                8),
        new(
            "strengthValue",
            "Strength value",
            OriginalCardFields.StrengthValue,
            999),
        new(
            "rainbowCard",
            "Rainbow card",
            OriginalCardFields.RainbowCard,
            1),
        .. CreatorPersonality.Preferences.Select(
            CreatePreferenceField),
        .. Traits.Select(
            trait =>
            {
                string traitKey = $"trait{trait.Index}";
                string traitLabel = trait.Label;
                int traitOffset = OriginalCardFields.Traits + trait.Index;

                return new RosterCard.CreatorCardField(
                    traitKey,
                    traitLabel,
                    traitOffset,
                    1);
            })
    ];

    internal static readonly IReadOnlyDictionary<string, RosterCard.CreatorCardField> FieldsByKey = Fields.ToDictionary(field => field.Key, StringComparer.Ordinal);

    private static RosterCard.CreatorCardField CreatePreferenceField((CreatorPreference Preference, string Label) preference)
    {
        string preferenceKey = CreatorPersonality.PreferenceKey(preference.Preference);
        int preferenceOffset = OriginalCardFields.Preferences + (int)preference.Preference;

        return new RosterCard.CreatorCardField(
            preferenceKey,
            preference.Label,
            preferenceOffset,
            1);
    }

    internal uint Get(string key)
    {
        return GetField(CurrentLook, FieldsByKey[key]);
    }

    private uint GetField(CreatorLook look, RosterCard.CreatorCardField field)
    {
        var source = IsStyleField(field) ? look : _defaultLook;
        if (source.Fields.TryGetValue(field.Key, out uint edited))
            return edited;
        if (source.Card.Length > 0)
            return RosterCard.ReadCreatorField(RosterCard.NativeFields(source.Card), field);

        return DefaultValue(field);
    }

    private static uint DefaultValue(RosterCard.CreatorCardField field)
    {
        return field.Key switch
        {
            // Preserve version-1 documents that omitted values before native defaults were verified.
            "chestShape" or "chestSoftness" or "mosaic" => 1,
            "pubicColor" => 0xff704735,
            "chestRoundness" or "lipOpacity" => 0,
            "tanOpacity" => DefaultTanOpacity,
            _ => field.Maximum == SliderMaximum ? SliderDefault : 0u
        };
    }

    internal void SetTrait(int traitIndex, bool enabled)
    {
        string traitKey = $"trait{traitIndex}";
        if ((uint)traitIndex >= TraitSlots)
        {
            throw new ArgumentOutOfRangeException(nameof(traitIndex));
        }

        uint traitFlag = enabled ? 1u : 0u;
        Set(traitKey, traitFlag);
    }

    internal void SetStatistic(string key, int tier)
    {
        if (key is not ("intelligence" or "strength") || tier is < 0 or > MaximumStatisticTier)
        {
            throw new ArgumentOutOfRangeException(nameof(tier));
        }
        // AA2Play 0x539F30 / 0x53A090. Choose once when edited, never during preview/render.
        ReadOnlySpan<int> low = [100, 200, 400, 600, 800];
        ReadOnlySpan<int> high = [199, 399, 599, 799, 899];
        var random = Random.Shared;
        int minimumStatisticValue = low[tier];
        int maximumExclusive = high[tier] + 1;
        uint statisticValue = (uint)random.Next(minimumStatisticValue, maximumExclusive);
        uint statisticTier = (uint)tier;
        Set(key, statisticTier);
        string statisticValueKey = key + "Value";
        Set(statisticValueKey, statisticValue);
        string statisticRankKey = key + "Rank";
        uint statisticRank = statisticValue / StatisticRankBandSize - 1;
        Set(statisticRankKey, statisticRank);
    }

    internal void Set(string key, uint fieldContents)
    {
        var field = FieldsByKey[key];
        if (field.Width == sizeof(byte) && fieldContents > field.Maximum)
        {
            string invalidFieldValueMessage = $"Invalid {field.Label} value.";
            throw new InvalidDataException(invalidFieldValueMessage);
        }

        var look = IsStyleField(field) ? CurrentLook : _defaultLook;
        look.Fields[key] = fieldContents;
        if (key == "maleHeight" && Gender == 0)
        {
            look.Fields["height"] = ((fieldContents >> 1) & 1) + 1;
            look.Fields["figure"] = fieldContents switch
            {
                MaximumMaleBodyType => 2u,
                0 => 0u,
                _ => 1u,
            };
        }
    }

    internal bool HasSameImportedAppearance(CreatorDocument other)
    {
        return StyleIndex == other.StyleIndex && ReferenceEquals(AppearanceCard, other.AppearanceCard);
    }

    internal CreatorDocument Clone()
    {
        return new()
        {
            Id = Id,
            Family = Family,
            Given = Given,
            AuthorName = AuthorName,
            Description = Description,
            LoverItem = LoverItem,
            FriendItem = FriendItem,
            SexualItem = SexualItem,
            Appearance = Appearance,
            _importedDecals = _importedDecals,
            EmbedCharacterAssets = EmbedCharacterAssets,
            EmbeddedAssets = EmbeddedAssets,
            StyleIndex = StyleIndex,
            _defaultLook = _defaultLook.Clone(),
            _alternateStyles = _alternateStyles.Select(CloneStyle).ToArray(),
            _importedAssets = _importedAssets,
            _importedPrograms = _importedPrograms,
            _editedPrograms = _editedPrograms,
            CoverStyle = CoverStyle,
            Cover = Cover,
            Portrait = Portrait
        };

        static CreatorStyle CloneStyle(CreatorStyle style)
        {
            return style with { Look = style.Look.Clone() };
        }
    }

    internal static CreatorDocument New(int gender)
    {
        if (gender is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(gender));
        }
        // AA2Edit 0x41bb40 (command 0x2731) loads these bundled presets.
        // Constructor defaults are only a fallback and do not describe this character.
        string name = $"def{gender:00}.png";
        var packed = Assets.Instance.ReadMember("jg2e01_00_00", name)
            ?? throw new InvalidDataException($"The original creator preset {name} is missing.");
        byte[] upgradedPresetBytes = CreatorNativePreset.Upgrade(packed);
        var document = Import(upgradedPresetBytes, "");
        if (document.Gender != gender)
        {
            string presetGenderMismatchMessage = $"The original creator preset {name} has the wrong gender.";
            throw new InvalidDataException(presetGenderMismatchMessage);
        }

        document.CoverStyle = CoverStyle.Default;
        document.Cover = [];
        document.Portrait = [];
        // 0x41caf0 clears garment patterns and installs the native garment flags.
        for (int index = 0; index < document.Wardrobe.Length; index++)
        {
            var slot = (WardrobeSlot)index;
            var outfit = document.Wardrobe[index];
            document.Wardrobe[index] = outfit with
            {
                SkirtPattern = default,
                UnderwearPattern = default,
                OnePieceFlag = gender == 1 && slot == WardrobeSlot.Swimsuit ? (byte)1 : (byte)0,
                UnderwearFlag = gender == 1 && slot != WardrobeSlot.Swimsuit ? (byte)1 : (byte)0,
                SkirtFlag = gender == 1 && slot == WardrobeSlot.Uniform ? (byte)1 : (byte)0,
                IndoorShoes = gender == 0 && slot == WardrobeSlot.Swimsuit ? MaleSwimsuitIndoorShoes : outfit.IndoorShoes
            };
        }

        return document;
    }


    private static byte[] BlankPreview()
    {
        using var image = Image.CreateEmpty(
            BlankPreviewDimension,
            BlankPreviewDimension,
            false,
            Image.Format.Rgba8);
        var background = new Color(0.2f, 0.23f, 0.28f);
        image.Fill(background);

        return image.SavePngToBuffer();
    }
}
