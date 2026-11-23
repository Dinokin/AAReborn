using Godot;
using AAReborn.Characters.Appearance;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private sealed record ModulePreview(CharacterRenderCard Card, int Outfit, bool OutdoorShoes, int? Clip,
        CharacterModel.EncounterOutfit? Body, bool PreserveDecals, ClothingPreviewState Clothing);

    private void QueueModuleClothing(ClothingPreviewState clothing)
    {
        if (_pendingModuleClothing is null)
            Callable.From(ApplyModuleClothing).CallDeferred();

        _pendingModuleClothing = clothing;
    }

    private void ApplyModuleClothing()
    {
        if (_pendingModuleClothing is not { } clothing)
            return;

        _pendingModuleClothing = null;
        if (_loadedGameplayAppearance is null || _modulePreview is not { } preview || preview.Clothing == clothing || IsQueuedForDeletion())
            return;

        var body = (preview.Body ?? new((int)clothing, false)) with
        {
            BodyVariant = (int)clothing
        };
        Display(preview.Card, useCase: preview.Outfit, resetCamera: false, outdoorShoes: preview.OutdoorShoes, conversationClip: preview.Clip,
            previewOutfit: body, preserveSkinLiquid: preview.PreserveDecals, conversationClothing: clothing);
    }
}
