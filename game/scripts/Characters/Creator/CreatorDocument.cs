using Godot;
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
    private const int NativeTraitsOffset = 0x6a2;
    private const int TraitSlots = 38;
    private const int TanTypeOffset = 0x445;
    private const int TanOpacityOffset = 0x446;
    private const int DefaultTanOpacity = 10;
    private const int SliderMaximum = 100;
    private const uint SliderDefault = 50;
    private const string PersonalityField = "personality";
    internal const int NativeTanChoiceCount = 6;
    private byte[] _importedCard = [];
    private object? _importedAppearanceVersion;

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
    public string Description
    {
        get;
        set;
    } = "";
    public int Gender
    {
        get;
        set;
    } = 1;
    public byte[] ImportedCard
    {
        get => _importedCard;
        set
        {
            if (!ReferenceEquals(_importedCard, value))
                _importedAppearanceVersion = new object();

            _importedCard = value;
        }
    }
    public byte[] Cover
    {
        get;
        set;
    } = [];
    public byte[] Portrait
    {
        get;
        set;
    } = [];
    public WardrobeOutfit[] Wardrobe
    {
        get;
        set;
    } = [];
    public Dictionary<string, uint> Values
    {
        get;
        set;
    } = new(StringComparer.Ordinal);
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
            RosterCard.NativePersonalityOffset,
            int.MaxValue),
        new(
            "maleHeight",
            "Body type",
            0x429,
            3), new(
                "height",
                "Height",
                0x42a,
                2),
        new(
            "figure",
            "Build",
            0x42b,
            2), new("headSize", "Head size", 0x42c),
        new("headLength", "Head length", 0x42d), new("waist", "Waist", 0x42e),
        new("chestSize", "Chest size", 0x42f), new("areolaSize", "Areola size", 0x430), new(
            "chestShape",
            "Chest shape",
            0x431,
            3),
        new("chestRoundness", "Chest roundness", 0x432), new("chestDirection", "Chest direction", 0x433),
        new("chestHeight", "Chest height", 0x434), new("chestSpacing", "Chest spacing", 0x435),
        new("chestDepth", "Chest depth", 0x436), new(
            "chestSoftness",
            "Chest softness",
            0x437,
            2),
        new(
            "skinColor",
            "Skin color",
            0x438,
            int.MaxValue,
            4),
        new(
            "pubicShape",
            "Pubic hair shape",
            0x43c,
            3), new("pubicOpacity", "Pubic hair opacity", 0x43d),
        new(
            "pubicColor",
            "Pubic hair color",
            0x43e,
            int.MaxValue,
            4),
        new(
            "nippleType",
            "Nipple type",
            0x442,
            3), new(
                "nippleColor",
                "Nipple color",
                0x443,
                7),
        new("nippleOpacity", "Nipple opacity", 0x444),
        new(
            "tanType",
            "Tan pattern",
            TanTypeOffset,
            byte.MaxValue),
        new("tanOpacity", "Tan strength", TanOpacityOffset),
        new(
            "mosaic",
            "Mosaic texture",
            0x447,
            5),
        new(
            "face",
            "Face",
            0x448,
            255), new("eyeWidth", "Eye width", 0x449),
        new("eyeHeight", "Eye height", 0x44a), new("eyePosition", "Eye position", 0x44b),
        new("eyeSpacing", "Eye spacing", 0x44c), new("eyeAngle", "Eye angle", 0x44d),
        new(
            "irisShape",
            "Iris shape",
            0x44e,
            255), new("irisWidth", "Iris width", 0x44f),
        new("irisHeight", "Iris height", 0x450), new("irisPosition", "Iris position", 0x451),
        new(
            "eyeTexture",
            "Eye texture",
            0x452,
            255), new(
                "eyeHighlight",
                "Eye highlight",
                0x453,
                255),
        new(
            "eyebrow",
            "Eyebrows",
            0x65e,
            255), new("eyebrowAngle", "Eyebrow angle", 0x65f),
        new(
            "eyebrowColor",
            "Eyebrow color",
            0x660,
            int.MaxValue,
            4),
        new(
            "leftEyeColor",
            "Left eye color",
            0x664,
            int.MaxValue,
            4),
        new(
            "rightEyeColor",
            "Right eye color",
            0x668,
            int.MaxValue,
            4),
        new(
            "eyelid",
            "Eyelids",
            0x66c,
            7), new(
                "upperLash",
                "Upper lashes",
                0x66d,
                7),
        new(
            "lowerLash",
            "Lower lashes",
            0x66e,
            7),
        new(
            "mole0",
            "Upper left mole",
            0x670,
            1), new(
                "mole1",
                "Upper right mole",
                0x671,
                1),
        new(
            "mole2",
            "Lower left mole",
            0x672,
            1), new(
                "mole3",
                "Lower right mole",
                0x673,
                1),
        new(
            "lipColor",
            "Lip color",
            0x674,
            7), new("lipOpacity", "Lip opacity", 0x675),
        new(
            "glasses",
            "Glasses",
            0x66f,
            255), new(
                "glassesColor",
                "Glasses color",
                0x676,
                int.MaxValue,
                4),
        new(
            "hair0",
            "Front",
            0x67a,
            255), new(
                "hair1",
                "Sides",
                0x67b,
                255),
        new(
            "hair2",
            "Back",
            0x67c,
            255), new(
                "hair3",
                "Extensions",
                0x67d,
                255),
        new("hairAdjust0", "Adjustment", 0x67e), new("hairAdjust1", "Adjustment", 0x67f),
        new("hairAdjust2", "Adjustment", 0x680), new("hairAdjust3", "Adjustment", 0x681),
        new(
            "hairFlip0",
            "Flip",
            0x682,
            1), new(
                "hairFlip1",
                "Flip",
                0x683,
                1),
        new(
            "hairFlip2",
            "Flip",
            0x684,
            1), new(
                "hairFlip3",
                "Flip",
                0x685,
                1),
        new(
            "hairColor",
            "Hair color",
            0x686,
            int.MaxValue,
            4),
        new(
            "sociability",
            "Sociability",
            0x69b,
            4),
        new(
            "virtue",
            "Virtue",
            0x69d,
            4), new(
                "orientation",
                "Orientation",
                0x69e,
                4),
        new(
            "fightingStyle",
            "Fighting style",
            0x69c,
            2), new(
                "voicePitch",
                "Voice pitch",
                0x6a1,
                4),
        new(
            "intelligence",
            "Intelligence",
            0x68a,
            4), new(
                "intelligenceRank",
                "Intelligence rank",
                0x68b,
                8),
        new(
            "intelligenceValue",
            "Intelligence value",
            0x68c,
            999,
            4),
        new(
            "strength",
            "Strength",
            0x690,
            5), new(
                "strengthRank",
                "Strength rank",
                0x691,
                8),
        new(
            "strengthValue",
            "Strength value",
            0x692,
            999,
            4),
        new(
            "rainbowCard",
            "Rainbow card",
            0x6c8,
            1),
        .. CreatorPersonality.Preferences.Select(
            CreatePreferenceField),
        .. Traits.Select(
            trait =>
            {
                string traitKey = $"trait{trait.Index}";
                string traitLabel = trait.Label;
                int traitOffset = NativeTraitsOffset + trait.Index;

                return new RosterCard.CreatorCardField(
                    traitKey,
                    traitLabel,
                    traitOffset,
                    1);
            })
    ];

    private static RosterCard.CreatorCardField CreatePreferenceField((CreatorPreference Preference, string Label) preference)
    {
        string preferenceKey = CreatorPersonality.PreferenceKey(preference.Preference);
        int preferenceOffset = CreatorPersonality.PreferenceOffset + (int)preference.Preference;

        return new RosterCard.CreatorCardField(
            preferenceKey,
            preference.Label,
            preferenceOffset,
            1);
    }

    internal uint Get(string key)
    {
        if (Values.TryGetValue(key, out var editedFieldContents))
        {
            return editedFieldContents;
        }

        var field = Fields.First(
            f => f.Key == key);
        if (ImportedCard.Length > 0)
        {
            return RosterCard.ReadCreatorField(RosterCard.NativeFields(ImportedCard), field);
        }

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

        string traitFieldKey = traitKey;
        uint traitFlag = enabled ? 1u : 0u;
        Set(traitFieldKey, traitFlag);
    }

    internal void SetStatistic(string key, int tier)
    {
        if (key is not ("intelligence" or "strength") || tier is < 0 or > MaximumStatisticTier)
        {
            throw new ArgumentOutOfRangeException(nameof(tier));
        }
        // AA2Play 0x539F30 / 0x53A090. Choose once when edited, never during preview/render.
        int[] low = [100, 200, 400, 600, 800], high = [199, 399, 599, 799, 899];
        var random = Random.Shared;
        int minimumStatisticValue = low[tier];
        int maximumExclusive = high[tier] + 1;
        uint statisticValue = (uint)random.Next(minimumStatisticValue, maximumExclusive);
        string statisticTierKey = key;
        uint statisticTier = (uint)tier;
        Set(statisticTierKey, statisticTier);
        string statisticValueKey = key + "Value";
        Set(statisticValueKey, statisticValue);
        string statisticRankKey = key + "Rank";
        uint statisticRank = statisticValue / StatisticRankBandSize - 1;
        Set(statisticRankKey, statisticRank);
    }

    internal void Set(string key, uint fieldContents)
    {
        var field = Fields.First(
            f => f.Key == key);
        if (field.Width == sizeof(byte) && fieldContents > field.Maximum)
        {
            string invalidFieldValueMessage = $"Invalid {field.Label} value.";
            throw new InvalidDataException(invalidFieldValueMessage);
        }

        Values[key] = fieldContents;
        if (key == "maleHeight" && Gender == 0)
        {
            Values["height"] = ((fieldContents >> 1) & 1) + 1;
            Values["figure"] = fieldContents switch
            {
                MaximumMaleBodyType => 2u,
                0 => 0u,
                _ => 1u,
            };
        }
    }

    internal bool HasSameImportedAppearance(CreatorDocument other)
    {
        return ReferenceEquals(_importedAppearanceVersion, other._importedAppearanceVersion);
    }

    internal CreatorDocument Clone()
    {
        return new()
        {
            Id = Id,
            Family = Family,
            Given = Given,
            Description = Description,
            LoverItem = LoverItem,
            FriendItem = FriendItem,
            SexualItem = SexualItem,
            Appearance = Appearance,
            EmbedCharacterAssets = EmbedCharacterAssets,
            EmbeddedAssets = EmbeddedAssets,
            Gender = Gender,
            AauStyleIndex = AauStyleIndex,
            AauAssetReferencesEdited = AauAssetReferencesEdited,
            _aauStyles = _aauStyles,
            _aauStyleEdits = _aauStyleEdits,
            _defaultAauStyleData = _defaultAauStyleData,
            _aauEyeEdits = _aauEyeEdits,
            _importedEyeTextures = _importedEyeTextures,
            _styledEyeTextures = _styledEyeTextures,
            _aauSliderEdits = _aauSliderEdits,
            _importedCard = _importedCard,
            _importedAppearanceVersion = _importedAppearanceVersion,
            Cover = Cover,
            Portrait = Portrait,
            Wardrobe = Wardrobe.ToArray(),
            Values = new(Values, StringComparer.Ordinal)
        };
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
