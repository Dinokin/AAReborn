internal readonly record struct CharacterAppearanceState(WardrobeSlot Outfit, ClothingPreviewState Clothing)
{
    internal static readonly CharacterAppearanceState Uniform = new(WardrobeSlot.Uniform, ClothingPreviewState.Dressed);

    internal ReadOnlySpan<byte> ReadOutfit(RosterMember member)
    {
        return WardrobeFile.Read(member).Slice((int)Outfit * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
    }
}
