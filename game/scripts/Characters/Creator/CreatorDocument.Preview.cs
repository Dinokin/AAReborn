using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed record CreatorPreviewChanges(bool Palette, bool Shape, bool EyeTextures);

internal sealed record CreatorPreviewUpdate(RosterMember Member, CreatorPreviewChanges Changes, byte[] AppearanceFields);

internal sealed partial class CreatorDocument
{
    private static readonly string[] PaletteFields = ["skinColor", "hairColor", "glassesColor", "eyebrowColor", "leftEyeColor", "rightEyeColor", "lipColor", "lipOpacity", "pubicShape", "pubicOpacity", "pubicColor", "nippleType", "nippleColor", "nippleOpacity", "tanType", "tanOpacity", "mosaic"];
    private static readonly HashSet<string> ShapeFields = ["headSize", "headLength", "waist", "chestSize", "areolaSize", "chestShape", "chestRoundness", "chestDirection", "chestHeight", "chestSpacing", "chestDepth", "chestSoftness", "eyeWidth", "eyeHeight", "eyePosition", "eyeSpacing", "eyeAngle", "irisWidth", "irisHeight", "irisPosition", "irisShape", "eyebrow", "eyebrowAngle", "glasses", "eyelid", "upperLash", "lowerLash", "mole0", "mole1", "mole2", "mole3", "hair0", "hair1", "hair2", "hair3", "hairFlip0", "hairFlip1", "hairFlip2", "hairFlip3", "hairAdjust0", "hairAdjust1", "hairAdjust2", "hairAdjust3"];
    private static readonly string[] EyeTextureFields = ["eyeTexture", "eyeHighlight"];
    private static readonly HashSet<string> NonVisualFields = ["personality", "sociability", "voicePitch", "fightingStyle", "rainbowCard"];

    internal static bool AppliesContinuousPreview(string key)
    {
        return PaletteFields.Contains(key) || ShapeFields.Contains(key);
    }

    internal CreatorPreviewUpdate PreparePreviewUpdate(CreatorPreviewChanges changes)
    {
        var member = ToMember();
        byte[] fields = changes.Palette || changes.Shape ? RosterCard.NativeFields(member.NativeCard!)[..RosterCard.NativePortraitLengthOffset].ToArray() : [];

        return new(member, changes, fields);
    }

    internal CreatorPreviewChanges? PreviewChangesFrom(CreatorDocument previous)
    {
        if (Gender != previous.Gender || !previous.HasSameImportedAppearance(this))
            return null;

        foreach (var field in Fields)
            if (RosterCard.HasCreatorAppearanceField(field) && !AppliesContinuousPreview(field.Key) && !EyeTextureFields.Contains(field.Key) &&
                !NonVisualFields.Contains(field.Key) && Changed(field.Key))
                return null;

        return new(CurrentLook.TanEdits != previous.CurrentLook.TanEdits || PaletteFields.Any(Changed), EditedExtraHair != previous.EditedExtraHair || ShapeFields.Any(Changed), previous.EyeEdits != EyeEdits || EyeTextureFields.Any(Changed));

        bool Changed(string key)
        {
            return previous.Get(key) != Get(key);
        }
    }

    internal enum OutfitSourceChange
    {
        None,
        Garments,
        Rebuild
    }

    internal OutfitSourceChange CompareOutfitSources(CreatorDocument previous, WardrobeSlot slot, WardrobeSlot previousSlot)
    {
        var before = previous.Appearance?.OutfitsFor(previousSlot) ?? [];
        var after = Appearance?.OutfitsFor(slot) ?? [];
        if (before.Length != after.Length)
            return OutfitSourceChange.Rebuild;

        if (after.IsEmpty)
            return OutfitSourceChange.None;

        if (slot != previousSlot || Get("chestSize") != previous.Get("chestSize") || Get("areolaSize") != previous.Get("areolaSize"))
            return OutfitSourceChange.Rebuild;

        var change = OutfitSourceChange.None;
        if (before != after)
        {
            for (int outfit = 0; outfit < after.Length; outfit++)
            {
                if (before[outfit].Style != after[outfit].Style)
                    return OutfitSourceChange.Rebuild;
                if (before[outfit].Garments != after[outfit].Garments)
                    change = OutfitSourceChange.Garments;
            }
        }

        return change;
    }
}
