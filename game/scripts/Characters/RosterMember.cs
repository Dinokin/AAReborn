using System.Collections.Concurrent;
using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters;

public sealed record RosterMember(string Family, string Given, int Gender, int Club, string Portrait, string CardFilename = "")
{
    private const int UnassignedPersonality = -1;
    private readonly ConcurrentDictionary<Guid, AauMemberAppearance> _moduleAppearances = new();
    private readonly ConcurrentDictionary<Guid, CharacterModuleVisuals> _moduleVisuals = new();
    public Guid CharacterId { get; init; } = Guid.NewGuid();
    internal byte[]? NativeCard { get; init; }
    internal AauMemberAppearance? ActiveAauAppearance => _moduleAppearances.GetValueOrDefault(CharacterId);
    internal byte[]? ModelCard => ActiveAauAppearance?.NativeCard ?? NativeCard;
    internal int ModelGender => ActiveAauAppearance is { } styled ? RosterCard.CardGender(styled.NativeCard) : Gender;

    internal void SetAauAppearance(AauMemberAppearance? appearance)
    {
        if (appearance is null)
            _moduleAppearances.TryRemove(CharacterId, out _);
        else
            _moduleAppearances[CharacterId] = appearance;
    }

    internal CharacterLiquidState Liquid { get; } = new();
    internal CharacterModuleVisuals ModuleVisuals => _moduleVisuals.GetOrAdd(CharacterId, static _ => new CharacterModuleVisuals());
    internal AauSliderValue[]? EditedAauSliders { get; init; }
    internal byte[]? ImportedCardData { get; init; }
    internal CharacterEmbeddedAsset[] EmbeddedAssets { get; init; } = [];
    internal CharacterAppearanceSettings? Appearance { get; init; }
    internal ImmutableDictionary<int, ExtendedHairSlots>? ExtendedHair { get; init; }
    internal ImmutableDictionary<int, ImmutableDictionary<HairPieceIndex, int>>? ExtendedHairPieces { get; init; }
    internal string AuthorName { get; init; } = "";
    internal ImmutableDictionary<int, ImmutableArray<CharacterAccessory>>? AccessoriesByLook { get; init; }
    internal ExtendedHairSlots ModelHair => HairForStyle(ActiveAauAppearance);
    internal AauTanEdits EditedTan { get; init; }
    internal AauEyeEdits? EditedAauEyes { get; init; }
    internal string? EditedHairHighlight { get; init; }
    internal ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? EditedExtraHair { get; init; }
    internal WardrobeOutfit[]? Wardrobe { get; init; }
    internal int Personality { get; init; } = UnassignedPersonality;

    internal ExtendedHairSlots HairForStyle(AauMemberAppearance? style)
    {
        return HairForLook(style?.Index ?? 0, style?.InheritsNativeFields == true);
    }

    internal ImmutableArray<CharacterAccessory> AccessoriesForLook(int look)
    {
        return AccessoriesByLook is { } looks && looks.TryGetValue(look, out var accessories) ? accessories : [];
    }

    internal ExtendedHairSlots HairForLook(int look, bool inheritsNativeFields = false)
    {
        if (ExtendedHair is not { } hair)
            return default;

        var selected = hair.GetValueOrDefault(look);

        return inheritsNativeFields ? selected.WithInheritedSlots(hair.GetValueOrDefault(0)) : selected;
    }
}
