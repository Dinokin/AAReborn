using System.Collections.Concurrent;
using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters;

internal readonly record struct CardPortrait(string Encoded, byte[]? Png = null);

public sealed record RosterMember(string Family, string Given, int Gender, int Club, string Portrait, string CardFilename = "")
{
    private const int UnassignedPersonality = -1;

    private readonly ConcurrentDictionary<Guid, AauMemberAppearance> _moduleAppearances = new();
    private readonly ConcurrentDictionary<Guid, CharacterModuleVisuals> _moduleVisuals = new();
    internal CardPortrait PortraitImage { get; init; } = new(Portrait);

    public string Portrait
    {
        get => PortraitImage.Png is { } png ? Convert.ToBase64String(png) : PortraitImage.Encoded;
        init => PortraitImage = new CardPortrait(value);
    }

    public Guid CharacterId { get; init; } = Guid.NewGuid();
    internal byte[]? NativeCard { get; init; }
    internal AauMemberAppearance? ActiveAauAppearance => _moduleAppearances.GetValueOrDefault(CharacterId);
    internal byte[]? ModelCard => ActiveAauAppearance?.NativeCard ?? NativeCard;
    internal int ModelGender => ActiveAauAppearance is { } styled ? RosterCard.CardGender(styled.NativeCard) : Gender;

    internal CharacterLiquidState Liquid { get; } = new();
    internal CharacterModuleVisuals ModuleVisuals => _moduleVisuals.GetOrAdd(CharacterId, static _ => new CharacterModuleVisuals());
    internal AauSliderValue[]? EditedAauSliders { get; init; }
    internal byte[]? ImportedCardData { get; init; }
    internal CharacterEmbeddedAsset[] EmbeddedAssets { get; init; } = [];
    internal AauTanEdits EditedTan { get; init; }
    internal AauEyeEdits? EditedAauEyes { get; init; }
    internal string? EditedHairHighlight { get; init; }
    internal ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? EditedExtraHair { get; init; }
    internal WardrobeOutfit[]? Wardrobe { get; init; }
    internal int Personality { get; init; } = UnassignedPersonality;

    internal void SetAauAppearance(AauMemberAppearance? appearance)
    {
        if (appearance is null)
            _moduleAppearances.TryRemove(CharacterId, out _);
        else
            _moduleAppearances[CharacterId] = appearance;
    }
}