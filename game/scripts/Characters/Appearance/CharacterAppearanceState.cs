using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Appearance;

internal enum ClothingPreviewState
{
    Naked = 0,
    Dressed = 1,
    PartlyUndressed = 2,
    Underwear = 3,
    ReducedUnderwear = 4
}

internal sealed record AauMemberAppearance(int Index, byte[] NativeCard);
internal readonly record struct WardrobeChange(ClothingPreviewState? Clothing = null, int? Skirt = null);

internal readonly record struct CharacterAppearanceState(WardrobeSlot Outfit, ClothingPreviewState Clothing, AauMemberAppearance? Style = null, int? Skirt = null)
{
    internal const int OutfitSlotCount = (int)WardrobeSlot.Club + 1;
    internal static readonly CharacterAppearanceState Uniform = new(WardrobeSlot.Uniform, ClothingPreviewState.Dressed);
    internal bool UseStoredStyle { get; init; }

    internal AauMemberAppearance? ResolveStyle(RosterMember member) => UseStoredStyle ? Style : Style ?? member.ActiveAauAppearance;

    internal WardrobeOutfit ReadOutfit(RosterMember member)
    {
        WardrobeOutfit outfit = ResolveStyle(member) is { } styled ? WardrobeFormat.ReadNativeOutfit(styled.NativeCard, Outfit) : member.Wardrobe?[(int)Outfit] ?? WardrobeFormat.ReadOutfit(member, Outfit);

        return Skirt is >= 0
            ? outfit with
            {
                SkirtLength = (byte)Skirt.Value
            }
            : outfit;
    }

    internal static bool HasSkirt(RosterMember member, int useCase)
    {
        WardrobeSlot slot = (uint)useCase < OutfitSlotCount ? (WardrobeSlot)useCase : WardrobeSlot.Club;
        var appearance = new CharacterAppearanceState(slot, ClothingPreviewState.Dressed);

        return appearance.ReadOutfit(member).HasSkirt(member.ModelGender);
    }
}