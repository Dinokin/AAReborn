using AAReborn.Formats.Original;

namespace AAReborn.Characters.Appearance;

internal readonly record struct CharacterAppearanceState(WardrobeSlot Outfit, ClothingPreviewState Clothing)
{
    internal const int OutfitSlotCount = (int)WardrobeSlot.Club + 1;
    internal static readonly CharacterAppearanceState Uniform = new(WardrobeSlot.Uniform, ClothingPreviewState.Dressed);

    internal WardrobeOutfit ReadOutfit(RosterMember member)
    {
        return member.Wardrobe?[(int)Outfit] ?? WardrobeFile.ReadOutfit(member, Outfit);
    }

    internal static bool HasSkirt(RosterMember member, int useCase)
    {
        var slot = (uint)useCase < OutfitSlotCount ? (WardrobeSlot)useCase : WardrobeSlot.Club;
        var appearance = new CharacterAppearanceState(slot, ClothingPreviewState.Dressed);

        return appearance.ReadOutfit(member).HasSkirt(member.Gender);
    }
}
