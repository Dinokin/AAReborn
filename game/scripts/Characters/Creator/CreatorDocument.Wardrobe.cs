using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    public WardrobeOutfit[] Wardrobe => CurrentLook.Wardrobe;

    internal void CopyOutfit(WardrobeSlot sourceSlot, WardrobeSlot destination)
    {
        Wardrobe[(int)destination] = Wardrobe[(int)sourceSlot];
    }

    internal void SelectOutfitStyle(WardrobeSlot slot, OriginalWardrobeCatalog.Style style)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot].SelectStyle(style);
    }

    internal void SetOutfitPattern(WardrobeSlot slot, bool skirt, WardrobePattern pattern)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot].WithPattern(skirt, pattern);
    }

    internal void SetOutfitGarments(WardrobeSlot slot, OutfitGarments garments)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot] with
        {
            Garments = garments
        };
    }

    internal ImmutableArray<uint> OutfitPalette(WardrobeSlot slot) => Wardrobe[(int)slot].Palette;

    internal void SetOutfitColor(WardrobeSlot slot, int part, uint rgb)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot].WithRgb(part, rgb);
    }

    internal byte PantyhoseOpacity(WardrobeSlot slot) => Wardrobe[(int)slot].PantyhoseOpacity;

    internal void SetPantyhoseOpacity(WardrobeSlot slot, byte opacity)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot].WithPantyhoseOpacity(opacity);
    }
}