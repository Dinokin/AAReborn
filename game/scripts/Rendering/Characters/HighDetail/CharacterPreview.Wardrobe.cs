using AAReborn.Characters.Appearance;
using AAReborn.Rendering.Characters.Shared;
using CharacterLighting = AAReborn.Rendering.Characters.Shared.Materials.CharacterLighting;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview
{
    private uint _dirtyOutfitParts;
    private CharacterModel.WardrobeActions? _wardrobeActions;

    internal bool WardrobeEditor { get; init; }
    internal AauMemberAppearance? WardrobeStyle { get; set; }

    private void RefreshEditorMeshes()
    {
        if (_model is null)
            return;

        _blinkMeshes = OrdinaryBlinkMeshes(_model);
        CharacterLighting.ForModel(_model)?.Refresh();

        _model.GetNodeOrNull<CharacterShadows>("CharacterShadows")?.RefreshMeshes();
    }

    internal void OutfitPartChanged(int part)
    {
        _dirtyOutfitParts |= 1u << part;
    }

    internal void ChangeLegwear(bool outdoorShoes)
    {
        if (_wardrobeActions?.UpdateLegs(outdoorShoes) == true)
            RefreshEditorMeshes();
    }

    internal void ChangeSkirtLength()
    {
        _wardrobeActions?.UpdateSkirt();
    }

    internal void ChangeWardrobePose(bool underwear = false)
    {
        _wardrobeActions?.UpdatePose?.Invoke(underwear);
        ReframeOutfit();
    }
}