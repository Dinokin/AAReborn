using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    public bool EmbedCharacterAssets
    {
        get; set;
    }

    public CharacterEmbeddedAsset[] EmbeddedAssets
    {
        get; set;
    } = [];

    public CharacterAppearanceSettings? Appearance
    {
        get;
        set;
    }

    internal bool AauAssetReferencesEdited
    {
        get; private set;
    }

    internal IReadOnlyList<AauFileOverride> AauFileRules()
    {
        if (ImportedCard.Length == 0)
            return [];

        return AauCardMetadata.Read(ImportedCard, RosterCard.PreviewLength(ImportedCard), loadAssets: false)?.ImportedFileOverrides ?? [];
    }

    internal void UpdateAauFileRules(AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        ImportedCard = AauCardMetadata.RewriteFileRules(ImportedCard, kind, rules);
        AauAssetReferencesEdited = true;
    }

    internal void CopyOutfit(WardrobeSlot sourceSlot, WardrobeSlot destination)
    {
        Wardrobe[(int)destination] = Wardrobe[(int)sourceSlot];
        if (Appearance?.MeshVisibility is not { } rules)
        {
            return;
        }

        var remaining = rules.Where(
            rule => rule.UseCase != destination);
        var copied = rules.Where(
            rule => rule.UseCase == sourceSlot).Select(
            rule => rule with { UseCase = destination });
        var visibility = remaining.Concat(copied).ToArray();
        Appearance = Appearance with
        {
            MeshVisibility = visibility.Length == 0 ? null : visibility
        };
    }

    internal bool? GetMeshVisibility(CharacterMeshPart part, WardrobeSlot useCase)
    {
        var rule = Appearance?.MeshVisibility?.LastOrDefault(
            rule => rule.UseCase == useCase && rule.Model.Equals(part.Model, StringComparison.OrdinalIgnoreCase) && rule.Frame == part.Path);

        return rule?.Visible;
    }

    internal void SetMeshVisibility(CharacterMeshPart part, WardrobeSlot useCase, bool visible)
    {
        if (GetMeshVisibility(part, useCase) == visible)
        {
            return;
        }
        var currentAppearance = Appearance ?? new CharacterAppearanceSettings();
        var rules = currentAppearance.MeshVisibility?.Where(
            rule => rule.UseCase != useCase || !rule.Model.Equals(part.Model, StringComparison.OrdinalIgnoreCase) || rule.Frame != part.Path).ToList() ?? [];
        rules.Add(new CharacterMeshVisibilityOverride(part.Model, part.Path, visible) { UseCase = useCase });
        Appearance = currentAppearance with
        {
            MeshVisibility = rules.ToArray()
        };
    }

    internal void ResetMeshVisibility(string model, WardrobeSlot useCase)
    {
        if (Appearance?.MeshVisibility is not { } currentVisibility)
        {
            return;
        }
        var remaining = currentVisibility.Where(
            rule => rule.UseCase != useCase || !rule.Model.Equals(model, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (remaining.Length == currentVisibility.Length)
        {
            return;
        }
        Appearance = Appearance with
        {
            MeshVisibility = remaining.Length == 0 ? null : remaining
        };
    }
}
