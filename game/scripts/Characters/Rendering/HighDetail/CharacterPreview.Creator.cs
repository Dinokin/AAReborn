using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;

namespace AAReborn.Characters.Rendering.HighDetail;

internal readonly record struct CreatorPreviewOutfit(int UseCase, ClothingPreviewState Clothing, bool OutdoorShoes);

public partial class CharacterPreview
{
    private WardrobeOutfit[] _creatorWardrobe = [];
    internal bool CreatorEditPending { get; private set; }

    internal void DisplayCreator(CreatorDocument document, CreatorPreviewOutfit outfit, bool reset)
    {
        RosterMember member = document.ToMember();
        _creatorWardrobe = member.Wardrobe!;
        Display(member, outfit.UseCase, reset, outfit.OutdoorShoes, previewOutfit: CharacterModel.EncounterOutfit.ForPreview(outfit.Clothing));
    }

    internal void CompleteCreatorEdit()
    {
        CreatorEditPending = false;
        FinishCreatorEdit?.Invoke();
    }

    internal bool TryRefreshCreator(CreatorDocument previous, CreatorDocument current, CreatorPreviewOutfit rendered, CreatorPreviewOutfit desired)
    {
        if (!PreviewAvailable || rendered.Clothing != desired.Clothing || rendered.OutdoorShoes != desired.OutdoorShoes)
            return false;

        if (current.PreviewChangesFrom(previous) is not { } changes)
            return false;

        WardrobeOutfit previousOutfit = previous.Wardrobe[rendered.UseCase];
        WardrobeOutfit currentOutfit = current.Wardrobe[desired.UseCase];

        if (currentOutfit.Style != previousOutfit.Style || currentOutfit.OnePieceFlag != previousOutfit.OnePieceFlag || currentOutfit.UnderwearFlag != previousOutfit.UnderwearFlag || currentOutfit.SkirtFlag != previousOutfit.SkirtFlag)
            return false;

        bool useCaseChanged = rendered.UseCase != desired.UseCase;
        current.Wardrobe.CopyTo(_creatorWardrobe, 0);

        if (useCaseChanged && !TryChangeUseCase(desired.UseCase))
            return false;

        if (!ReferenceEquals(previous.EditedAauSliders, current.EditedAauSliders) && current.AauSliderValues() is { } sliders)
        {
            _updateAauSliders?.Invoke(sliders);
            ReframeOutfit();
            CreatorEditPending = true;
        }

        if (previous.EditedHairHighlight != current.EditedHairHighlight)
            UpdateHairHighlight?.Invoke(current.EditedHairHighlight);

        if (changes.Palette || changes.Shape || changes.EyeTextures)
        {
            ApplyCreatorPreviewChanges(current.PreparePreviewUpdate(changes));
            CreatorEditPending |= changes.Shape;
        }

        if (!useCaseChanged)
            RefreshCreatorOutfit(previousOutfit, currentOutfit, desired.OutdoorShoes);

        return true;
    }

    private void ApplyCreatorPreviewChanges(CreatorPreviewUpdate update)
    {
        if (update.Changes.EyeTextures)
            _updateEyeTextures?.Invoke(update.Member);

        if (update.Changes.Palette)
            _updatePalette?.Invoke(update.AppearanceFields, update.Member.EditedTan);

        if (update.Changes.Shape && _updateShape?.Invoke(update.AppearanceFields, update.Member) == true)
        {
            RefreshEditorMeshes();
            ReframeOutfit();
        }
    }

    private bool TryChangeUseCase(int useCase)
    {
        if (_changeUseCase?.Invoke(useCase) != true)
            return false;

        RefreshEditorMeshes();

        return true;
    }

    private void RefreshCreatorOutfit(WardrobeOutfit previousOutfit, WardrobeOutfit currentOutfit, bool outdoorShoes)
    {
        for (var part = 0; part < WardrobeOutfit.PaletteColorCount; part++)
        {
            if (previousOutfit.Palette[part] != currentOutfit.Palette[part])
                OutfitPartChanged(part);
        }

        if (previousOutfit.SkirtPattern != currentOutfit.SkirtPattern)
            OutfitPartChanged((int)GarmentPart.Skirt);

        if (previousOutfit.UnderwearPattern != currentOutfit.UnderwearPattern)
            OutfitPartChanged((int)GarmentPart.Underwear);

        bool legwearChanged = previousOutfit.Socks != currentOutfit.Socks || previousOutfit.IndoorShoes != currentOutfit.IndoorShoes || previousOutfit.OutdoorShoes != currentOutfit.OutdoorShoes;

        if (legwearChanged)
            ChangeLegwear(outdoorShoes);

        if (previousOutfit.SkirtLength != currentOutfit.SkirtLength)
            ChangeSkirtLength();
    }
}