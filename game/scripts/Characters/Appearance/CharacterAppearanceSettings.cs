using System.Collections.Immutable;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Textures;
using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

// DEVIATION: original AA2 has no per-style accessory attachments; Reborn saves them to support custom props.
public sealed record CharacterAccessory(string Source, string Bone, Godot.Vector3 Position, Godot.Vector3 Rotation, Godot.Vector3 Scale, bool Physics)
{
    internal ImmutableSortedDictionary<AccessoryDyeSlot, uint> Colors { get; init; } = ImmutableSortedDictionary<AccessoryDyeSlot, uint>.Empty;
}

internal enum AccessoryDyeSlot : byte
{
    Primary = GarmentPart.Primary,
    Secondary = GarmentPart.Secondary,
    Tertiary = GarmentPart.Tertiary,
    Quaternary = GarmentPart.Quaternary,
    Skirt = GarmentPart.Skirt,
    SecondarySkirt = GarmentPart.SecondarySkirt,
    Underwear = GarmentPart.Underwear,
    Socks = GarmentPart.Socks,
    IndoorShoes = GarmentPart.IndoorShoes,
    Hair = 10,
    Glasses = 11
}

internal readonly record struct HairColorStop(byte Position, uint Color);

internal enum SkinDecalRegion : byte
{
    Body = 0,
    Arms = 1,
    Face = 2
}

internal sealed record SkinDecal(string Source, SkinDecalRegion Region, Godot.Vector2 Center, float Size, float Rotation, Godot.Color Tint)
{
    internal const string Directory = "decals";
    internal bool UseTint { get; init; }

    internal static SkinDecalRegion? RegionForPart(ReadOnlySpan<char> part)
    {
        return part switch
        {
            "body_00" => SkinDecalRegion.Body,
            "ude_00" => SkinDecalRegion.Arms,
            "kao" => SkinDecalRegion.Face,
            _ => null
        };
    }

    internal static bool IsSource(string source)
    {
        if (source.Length > AauCardMetadata.MaximumTextCharacters || !source.StartsWith(Directory + "/", StringComparison.OrdinalIgnoreCase) || !CharacterTextureFormat.IsSupported(source) || source.Contains('\\'))
            return false;

        try
        {
            AauCardMetadata.NormalizeAssetPath("override/" + source);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}

[Flags]
internal enum FaceThroughHair : byte
{
    None = 0,
    Eyes = 1,
    Eyebrows = 2
}

internal sealed record HairDye(bool Horizontal, ImmutableArray<HairColorStop> Stops)
{
    internal const byte End = 100;
}

internal sealed record AdditionalOutfit(int Style, ImmutableArray<uint> Palette, ImmutableArray<CharacterMeshVisibilityOverride> MeshVisibility)
{
    internal OutfitGarments? Garments { get; init; }

    internal WardrobeOutfit Resolve(WardrobeOutfit baseOutfit, OriginalWardrobeCatalog.Style style)
    {
        return baseOutfit.SelectStyle(style, Palette, Garments);
    }
}

public sealed record CharacterAppearanceSettings
{
    // DEVIATION: original AA2 has fixed skin markings; Reborn stores ordered decals so players can place their own images.
    internal ImmutableArray<SkinDecal> Decals { get; init; } = [];

    // DEVIATION: original AA2 takes these stencil markings from the face model. Reborn also allows per-card selection.
    internal FaceThroughHair VisibleThroughHair { get; init; }

    // DEVIATION: original AA2 shares one hair color; Reborn can dye each part separately for multicolor hairstyles.
    internal ImmutableDictionary<int, HairDye> HairDyes { get; init; } = ImmutableDictionary<int, HairDye>.Empty;
    // DEVIATION: original AA2 equips one style per wardrobe slot; Reborn layers additional styles. Reason: allow players to mix individual garments.
    internal ImmutableDictionary<WardrobeSlot, ImmutableArray<AdditionalOutfit>> AdditionalOutfits { get; init; } = ImmutableDictionary<WardrobeSlot, ImmutableArray<AdditionalOutfit>>.Empty;

    internal ImmutableArray<AdditionalOutfit> OutfitsFor(WardrobeSlot slot)
    {
        return AdditionalOutfits.TryGetValue(slot, out var outfits) ? outfits : [];
    }

    internal CharacterAppearanceSettings WithOutfits(WardrobeSlot slot, ImmutableArray<AdditionalOutfit> outfits)
    {
        return this with { AdditionalOutfits = outfits.IsEmpty ? AdditionalOutfits.Remove(slot) : AdditionalOutfits.SetItem(slot, outfits) };
    }

    internal ReadOnlySpan<CharacterMeshVisibilityOverride> VisibilityFor(WardrobeSlot slot, int outfitIndex)
    {
        return outfitIndex == 0 ? MeshVisibility : OutfitsFor(slot)[outfitIndex - 1].MeshVisibility.AsSpan();
    }

    public CharacterMeshVisibilityOverride[]? MeshVisibility
    {
        get; init;
    }
}

public sealed record CharacterMeshVisibilityOverride(string Model, string Frame, bool Visible)
{
    internal bool Matches(string model, string frame)
    {
        return Frame == frame && Model.Equals(model, StringComparison.OrdinalIgnoreCase);
    }

    public WardrobeSlot UseCase
    {
        get; init;
    } = WardrobeSlot.Uniform;
}
