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
        byte[] imported = CharacterCardAssets.ReadSourceCard(Appearance, ImportedCard, Assets.DataDirectory);
        if (imported.Length > 0)
        {
            int preview = RosterCard.PreviewLength(imported);
            if (imported[preview + NativeGenderOffset] == Gender)
            {
                byte[] source = RosterCard.AppearanceSource(imported);
                if (source.Length > 0)
                {
                    int sourcePreview = RosterCard.PreviewLength(source);
                    overrides = CardModelOverrides.Read(source, sourcePreview);
                }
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

    internal void SetAppearanceChoice(CreatorAppearanceKind kind, string value)
    {
        var current = Appearance ?? new CharacterAppearanceSettings();
        Appearance = kind switch
        {
            CreatorAppearanceKind.SkinTable => current with { SkinTable = value },
            CreatorAppearanceKind.BodyStyle => current with { BodyStyle = value },
            CreatorAppearanceKind.Tan => current with { Tan = value },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal void SetTanColor(uint color)
    {
        var current = Appearance ?? new CharacterAppearanceSettings();
        Appearance = current with
        {
            TanColor = color
        };
    }

    internal void CopyOutfit(WardrobeSlot source, WardrobeSlot destination)
    {
        int sourceOffset = (int)source * WardrobeFile.RecordSize;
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
            rule => rule.UseCase == source).Select(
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
        var current = Appearance ?? new CharacterAppearanceSettings();
        var rules = current.MeshVisibility?.Where(
            rule => rule.UseCase != useCase || !rule.Model.Equals(part.Model, StringComparison.OrdinalIgnoreCase) || rule.Frame != part.Path).ToList() ?? [];
        rules.Add(new CharacterMeshVisibilityOverride(part.Model, part.Path, visible) { UseCase = useCase });
        Appearance = current with
        {
            MeshVisibility = rules.ToArray()
        };
    }

    internal void ResetMeshVisibility(string model, WardrobeSlot useCase)
    {
        if (Appearance?.MeshVisibility is not { } current)
        {
            return;
        }
        var remaining = current.Where(
            rule => rule.UseCase != useCase || !rule.Model.Equals(model, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (remaining.Length == current.Length)
        {
            return;
        }
        Appearance = Appearance with
        {
            MeshVisibility = remaining.Length == 0 ? null : remaining
        };
    }
}
