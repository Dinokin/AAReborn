using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private const uint MaximumMaleBodyType = 3;
    private const int DefaultTanOpacity = 10;
    private const int SliderMaximum = 100;
    private const uint SliderDefault = 50;
    private const string PersonalityField = "personality";

    internal static readonly (int Index, string Label)[] Traits =
    [
        (0, "Easygoing"),
        (1, "Affable"),
        (2, "Bad with guys"),
        (3, "Bad with girls"),
        (4, "Charming"),
        (5, "Tsundere"),
        (6, "Chivalrous"),
        (7, "Trendy"),
        (8, "Obedient"),
        (9, "Positive"),
        (10, "Shy"),
        (11, "Jealous"),
        (12, "Melancholic"),
        (14, "Serious"),
        (15, "Calm"),
        (16, "Impulsive"),
        (17, "Absentminded"),
        (18, "Violent"),
        (19, "Passive"),
        (20, "Meddlesome"),
        (21, "Class president"),
        (22, "Chatty"),
        (23, "Always hungry"),
        (24, "Romantic"),
        (25, "Singleminded"),
        (26, "Indecisive"),
        (27, "Competitive"),
        (28, "Scheming"),
        (29, "Diligent"),
        (30, "Wild"),
        (32, "Sweaty"),
        (33, "Evil"),
        (34, "Deaf"),
        (37, "Lucky")
    ];

    // Disk offsets verified against card-v103-layout.csv and CharacterData.h.
    private static readonly RosterCard.CreatorCardField[] Fields =
    [
        new(PersonalityField, "Personality", OriginalCardFields.PersonalityField, byte.MaxValue),
        new("maleHeight", "Body type", OriginalCardFields.MaleHeight, 3),
        new("height", "Height", OriginalCardFields.Height, 2),
        new("figure", "Build", OriginalCardFields.Figure, 2),
        new("headSize", "Head size", OriginalCardFields.HeadSize),
        new("headLength", "Head length", OriginalCardFields.HeadLength),
        new("waist", "Waist", OriginalCardFields.Waist),
        new("chestSize", "Chest size", OriginalCardFields.ChestSize),
        new("areolaSize", "Areola size", OriginalCardFields.AreolaSize),
        new("chestShape", "Chest shape", OriginalCardFields.ChestShape, 3),
        new("chestRoundness", "Chest roundness", OriginalCardFields.ChestRoundness),
        new("chestDirection", "Chest direction", OriginalCardFields.ChestDirection),
        new("chestHeight", "Chest height", OriginalCardFields.ChestHeight),
        new("chestSpacing", "Chest spacing", OriginalCardFields.ChestSpacing),
        new("chestDepth", "Chest depth", OriginalCardFields.ChestDepth),
        new("chestSoftness", "Chest softness", OriginalCardFields.ChestSoftness, 2),
        new("skinColor", "Skin color", OriginalCardFields.SkinColor, int.MaxValue),
        new("pubicShape", "Pubic hair shape", OriginalCardFields.PubicShape, byte.MaxValue),
        new("pubicOpacity", "Pubic hair opacity", OriginalCardFields.PubicOpacity),
        new("pubicColor", "Pubic hair color", OriginalCardFields.PubicColor, int.MaxValue),
        new("nippleType", "Nipple type", OriginalCardFields.NippleType, byte.MaxValue),
        new("nippleColor", "Nipple color", OriginalCardFields.NippleColor, byte.MaxValue),
        new("nippleOpacity", "Nipple opacity", OriginalCardFields.NippleOpacity),
        new("tanType", "Tan pattern", OriginalCardFields.TanType, byte.MaxValue),
        new("tanOpacity", "Tan strength", OriginalCardFields.TanOpacity),
        new("mosaic", "Mosaic texture", OriginalCardFields.Mosaic, byte.MaxValue),
        new("face", "Face", OriginalCardFields.Face, 255),
        new("eyeWidth", "Eye width", OriginalCardFields.EyeWidth),
        new("eyeHeight", "Eye height", OriginalCardFields.EyeHeight),
        new("eyePosition", "Eye position", OriginalCardFields.EyePosition),
        new("eyeSpacing", "Eye spacing", OriginalCardFields.EyeSpacing),
        new("eyeAngle", "Eye angle", OriginalCardFields.EyeAngle),
        new("irisShape", "Iris shape", OriginalCardFields.IrisShape, 255),
        new("irisWidth", "Iris width", OriginalCardFields.IrisWidth),
        new("irisHeight", "Iris height", OriginalCardFields.IrisHeight),
        new("irisPosition", "Iris position", OriginalCardFields.IrisPosition),
        new("eyeTexture", "Eye texture", OriginalCardFields.EyeTexture, 255),
        new("eyeHighlight", "Eye highlight", OriginalCardFields.EyeHighlight, 255),
        new("eyebrow", "Eyebrows", OriginalCardFields.Eyebrow, 255),
        new("eyebrowAngle", "Eyebrow angle", OriginalCardFields.EyebrowAngle),
        new("eyebrowColor", "Eyebrow color", OriginalCardFields.EyebrowColor, int.MaxValue),
        new("leftEyeColor", "Left eye color", OriginalCardFields.LeftEyeColor, int.MaxValue),
        new("rightEyeColor", "Right eye color", OriginalCardFields.RightEyeColor, int.MaxValue),
        new("eyelid", "Eyelids", OriginalCardFields.Eyelid, byte.MaxValue),
        new("upperLash", "Upper lashes", OriginalCardFields.UpperLash, byte.MaxValue),
        new("lowerLash", "Lower lashes", OriginalCardFields.LowerLash, byte.MaxValue),
        new("mole0", "Upper left mole", OriginalCardFields.Mole0, 1),
        new("mole1", "Upper right mole", OriginalCardFields.Mole1, 1),
        new("mole2", "Lower left mole", OriginalCardFields.Mole2, 1),
        new("mole3", "Lower right mole", OriginalCardFields.Mole3, 1),
        new("lipColor", "Lip color", OriginalCardFields.LipColor, byte.MaxValue),
        new("lipOpacity", "Lip opacity", OriginalCardFields.LipOpacity),
        new("glasses", "Glasses", OriginalCardFields.Glasses, 255),
        new("glassesColor", "Glasses color", OriginalCardFields.GlassesColor, int.MaxValue),
        new("hair0", "Front", OriginalCardFields.Hair0, byte.MaxValue),
        new("hair1", "Sides", OriginalCardFields.Hair1, byte.MaxValue),
        new("hair2", "Back", OriginalCardFields.Hair2, byte.MaxValue),
        new("hair3", "Extensions", OriginalCardFields.Hair3, byte.MaxValue),
        new("hairAdjust0", "Adjustment", OriginalCardFields.HairAdjust0),
        new("hairAdjust1", "Adjustment", OriginalCardFields.HairAdjust1),
        new("hairAdjust2", "Adjustment", OriginalCardFields.HairAdjust2),
        new("hairAdjust3", "Adjustment", OriginalCardFields.HairAdjust3),
        new("hairFlip0", "Flip", OriginalCardFields.HairFlip0, 1),
        new("hairFlip1", "Flip", OriginalCardFields.HairFlip1, 1),
        new("hairFlip2", "Flip", OriginalCardFields.HairFlip2, 1),
        new("hairFlip3", "Flip", OriginalCardFields.HairFlip3, 1),
        new("hairColor", "Hair color", OriginalCardFields.HairColor, int.MaxValue),
        new("sociability", "Sociability", OriginalCardFields.Sociability, 4),
        new("virtue", "Virtue", OriginalCardFields.Virtue, 4),
        new("orientation", "Orientation", OriginalCardFields.Orientation, 4),
        new("fightingStyle", "Fighting style", OriginalCardFields.FightingStyle, 2),
        new("voicePitch", "Voice pitch", OriginalCardFields.VoicePitch, 4),
        new("intelligence", "Intelligence", OriginalCardFields.Intelligence, 4),
        new("intelligenceRank", "Intelligence rank", OriginalCardFields.IntelligenceRank, 8),
        new("intelligenceValue", "Intelligence value", OriginalCardFields.IntelligenceValue, 999),
        new("strength", "Strength", OriginalCardFields.Strength, 5),
        new("strengthRank", "Strength rank", OriginalCardFields.StrengthRank, 8),
        new("strengthValue", "Strength value", OriginalCardFields.StrengthValue, 999),
        new("rainbowCard", "Rainbow card", OriginalCardFields.RainbowCard, 1),
        .. CreatorPersonality.Preferences.Select(CreatePreferenceField),
        .. Traits.Select(CreateTraitField)
    ];

    internal static readonly IReadOnlyDictionary<string, RosterCard.CreatorCardField> FieldsByKey = Fields.ToDictionary(field => field.Key, StringComparer.Ordinal);

    private static RosterCard.CreatorCardField CreateTraitField((int Index, string Label) trait) => new($"trait{trait.Index}", trait.Label, OriginalCardFields.Traits + trait.Index, 1);

    private static RosterCard.CreatorCardField CreatePreferenceField((CreatorPreference Preference, string Label) preference)
    {
        string preferenceKey = CreatorPersonality.PreferenceKey(preference.Preference);
        int preferenceOffset = OriginalCardFields.Preferences + (int)preference.Preference;

        return new RosterCard.CreatorCardField(preferenceKey, preference.Label, preferenceOffset, 1);
    }

    internal uint Get(string key) => GetField(CurrentLook, FieldsByKey[key]);

    private uint GetField(CreatorLook look, RosterCard.CreatorCardField field)
    {
        CreatorLook source = IsStyleField(field) ? look : _defaultLook;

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

    internal void Set(string key, uint fieldContents)
    {
        RosterCard.CreatorCardField field = FieldsByKey[key];

        if (field.Width == sizeof(byte) && fieldContents > field.Maximum)
        {
            var invalidFieldValueMessage = $"Invalid {field.Label} value.";

            throw new InvalidDataException(invalidFieldValueMessage);
        }

        CreatorLook look = IsStyleField(field) ? CurrentLook : _defaultLook;
        look.Fields[key] = fieldContents;

        if (key == "maleHeight" && Gender == 0)
        {
            look.Fields["height"] = ((fieldContents >> 1) & 1) + 1;

            look.Fields["figure"] = fieldContents switch
            {
                MaximumMaleBodyType => 2u,
                0 => 0u,
                _ => 1u
            };
        }
    }
}