using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Characters.Creator;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail;

internal readonly record struct CreatorPreviewOutfit(int UseCase, ClothingPreviewState Clothing, bool OutdoorShoes);

public partial class CharacterPreview
{
    private Func<int, bool>? _changeUseCase;
    private HashSet<string>? _creatorTextureNames;
    private WardrobeOutfit[] _creatorWardrobe = [];
    private CharacterConversationAnimation? _editorAnimation;
    private float _editorEyeOpenness = CharacterFaceAnimation.OpennessCap;
    private Action<AauSliderValue[]>? _updateAauSliders;
    private Action<RosterMember>? _updateEyeTextures;
    private Action<byte[], AauTanEdits>? _updatePalette;
    private Func<byte[], RosterMember, bool>? _updateShape;

    internal bool CreatorEditPending { get; private set; }
    internal int EditorPoseNumber { get; private set; }
    internal int LastEditorPoseNumber { get; private set; }
    internal IEnumerable<string> CreatorTextureNames => _creatorTextureNames ?? Enumerable.Empty<string>();
    private Action? FinishCreatorEdit { get; set; }
    internal bool EditorInput { get; init; }
    private Action<string?>? UpdateHairHighlight { get; set; }

    internal int AdjacentEditorPose(bool next)
    {
        if (_editorAnimation is null)
            return EditorPoseNumber;

        int step = next ? 1 : -1;

        for (int clip = EditorPoseNumber + step; (uint)clip <= (uint)LastEditorPoseNumber; clip += step)
        {
            // Slot zero is the reference pose. Other frame-zero slots are padding.
            if (clip == 0 || _editorAnimation.PhotoFrameRange(clip) != Vector2.Zero)
                return clip;
        }

        return EditorPoseNumber;
    }

    internal void ApplyEditorPose(int number, bool restorePhotoPose, float? frame = null)
    {
        if (_editorAnimation is null || (uint)number > (uint)LastEditorPoseNumber)
            return;

        EditorPoseNumber = number;
        _editorAnimation.SelectClip(number, restorePhotoPose, frame);
        ReframeOutfit();
    }

    private void BindCreatorShape(Func<byte[], RosterMember, bool> update, Action finish)
    {
        _updateShape = update;
        FinishCreatorEdit = finish;
    }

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