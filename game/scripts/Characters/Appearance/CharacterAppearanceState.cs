using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Appearance;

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
        WardrobeOutfit outfit = ResolveStyle(member) is { } styled ? ReadStyleOutfit(styled) : member.Wardrobe?[(int)Outfit] ?? WardrobeFile.ReadOutfit(member, Outfit);

        return Skirt is >= 0
            ? outfit with
            {
                SkirtLength = (byte)Skirt.Value
            }
            : outfit;
    }

    private WardrobeOutfit ReadStyleOutfit(AauMemberAppearance appearance)
    {
        ReadOnlySpan<byte> fields = RosterCard.NativeFields(appearance.NativeCard);
        int offset = WardrobeFile.Offset + (int)Outfit * WardrobeFile.RecordSize;

        return WardrobeFile.DecodeOutfit(fields.Slice(offset, WardrobeFile.RecordSize));
    }

    internal static bool HasSkirt(RosterMember member, int useCase)
    {
        WardrobeSlot slot = (uint)useCase < OutfitSlotCount ? (WardrobeSlot)useCase : WardrobeSlot.Club;
        var appearance = new CharacterAppearanceState(slot, ClothingPreviewState.Dressed);

        return appearance.ReadOutfit(member).HasSkirt(member.ModelGender);
    }
}