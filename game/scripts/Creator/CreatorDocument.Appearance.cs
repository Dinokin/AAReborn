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

    internal CardModelOverrides GetAppearanceOverrides()
    {
        CardModelOverrides? overrides = null;
        byte[] imported = ImportedCard;
        if (imported.Length > 0)
        {
            int preview = RosterCard.PreviewLength(imported);
            if (imported[preview + NativeGenderOffset] == Gender)
            {
                overrides = CardModelOverrides.ReadStyle(imported, preview, AauStyleIndex);
            }
        }

        overrides ??= new CardModelOverrides();

        return overrides.WithAppearance(Appearance, Gender).WithEmbeddedAssets(EmbeddedAssets);
    }

    internal string GetAppearanceChoice(CreatorAppearanceKind kind)
    {
        var overrides = GetAppearanceOverrides();

        return kind switch
        {
            CreatorAppearanceKind.SkinTable => overrides.GetSkinTable(Gender),
            CreatorAppearanceKind.BodyStyle => overrides.BodyStyle,
            CreatorAppearanceKind.Tan => overrides.CustomTan,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal void SetAppearanceChoice(CreatorAppearanceKind kind, string assetChoice)
    {
        var currentAppearance = Appearance ?? new CharacterAppearanceSettings();
        Appearance = kind switch
        {
            CreatorAppearanceKind.SkinTable => currentAppearance with { SkinTable = assetChoice },
            CreatorAppearanceKind.BodyStyle => currentAppearance with { BodyStyle = assetChoice },
            CreatorAppearanceKind.Tan => currentAppearance with { Tan = assetChoice },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal void SetTanColor(uint color)
    {
        var currentAppearance = Appearance ?? new CharacterAppearanceSettings();
        Appearance = currentAppearance with
        {
            TanColor = color
        };
    }

    internal void CopyOutfit(WardrobeSlot sourceSlot, WardrobeSlot destination)
    {
        int sourceOffset = (int)sourceSlot * WardrobeFile.RecordSize;
        int destinationOffset = (int)destination * WardrobeFile.RecordSize;
        var sourceRecord = Wardrobe.AsSpan(sourceOffset, WardrobeFile.RecordSize);
        var destinationRecord = Wardrobe.AsSpan(destinationOffset, WardrobeFile.RecordSize);
        sourceRecord.CopyTo(destinationRecord);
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
