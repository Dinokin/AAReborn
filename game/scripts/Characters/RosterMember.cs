using System.Text.Json.Serialization;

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
    [JsonInclude]
    internal byte[]? NativeCard
    {
        get; init;
    }
    internal CharacterLiquidState Liquid { get; } = new();
    [JsonInclude]
    internal int AauStyleIndex
    {
        get; init;
    }
    internal AauSliderValue[]? EditedAauSliders
    {
        get; init;
    }
    [JsonInclude]
    internal byte[]? ImportedCardData
    {
        get; init;
    }
    [JsonInclude]
    internal CharacterEmbeddedAsset[] EmbeddedAssets
    {
        get; init;
    } = [];
    [JsonInclude]
    internal CharacterAppearanceSettings? Appearance
    {
        get; init;
    }
    [JsonInclude]
    internal bool EyeTextureEdited
    {
        get; init;
    }
    [JsonInclude]
    internal bool EyeHighlightEdited
    {
        get; init;
    }
    [JsonInclude]
    internal byte[]? Wardrobe
    {
        get; init;
    }
    [JsonInclude]
    internal int Personality
    {
        get;
        init;
    } = UnassignedPersonality;
}
