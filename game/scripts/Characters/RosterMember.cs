using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;

namespace AAReborn.Characters;

public sealed record RosterMember(
    string Family,
    string Given,
    int Gender,
    int Club,
    string Portrait,
    string CardFilename = "")
{
    private const int UnassignedPersonality = -1;
    public Guid CharacterId { get; init; } = Guid.NewGuid();
    internal byte[]? NativeCard
    {
        get; init;
    }
    internal CharacterLiquidState Liquid { get; } = new();
    internal int AauStyleIndex
    {
        get; init;
    }
    internal AauSliderValue[]? EditedAauSliders
    {
        get; init;
    }
    internal byte[]? ImportedCardData
    {
        get; init;
    }
    internal CharacterEmbeddedAsset[] EmbeddedAssets
    {
        get; init;
    } = [];
    internal CharacterAppearanceSettings? Appearance
    {
        get; init;
    }
    internal AauEyeEdits? EditedAauEyes
    {
        get; init;
    }
    internal WardrobeOutfit[]? Wardrobe
    {
        get; init;
    }
    internal int Personality
    {
        get;
        init;
    } = UnassignedPersonality;
}
