using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Rendering.Characters.Shared;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview
{
    private ConversationWardrobe? _conversationWardrobe;

    internal void ApplyConversationWardrobe(WardrobeChange change)
    {
        if (_model is not { } previousModel || _conversationWardrobe is not { Presentation.Clothing: { } currentClothing } wardrobe)
            return;

        CharacterModel.ConversationClothing clothing = currentClothing;

        if (change.Clothing is { } state)
            clothing = clothing with
            {
                State = state,
                HideSkirt = null,
                SkirtBranch = null
            };

        if (change.Skirt is { } skirt)
            clothing = clothing with
            {
                SkirtBranch = skirt,
                HideSkirt = skirt < 0
            };

        if (clothing == currentClothing)
            return;

        CharacterModel.ConversationPresentation presentation = wardrobe.Presentation with
        {
            Clothing = clothing
        };

        ConversationWardrobe updated = wardrobe with
        {
            Presentation = presentation
        };

        try
        {
            if (PartnerModels is not { ChangeConversationClothing: { } apply } partner || !partner.Matches(wardrobe.Member, wardrobe.Member.ActiveAauAppearance) || !apply(clothing))
                RebuildConversationWardrobe(previousModel, updated, clothing);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            return;
        }

        _conversationWardrobe = updated;
        UpdateConversationViewport();
    }

    private void RebuildConversationWardrobe(Node3D previousModel, ConversationWardrobe wardrobe, CharacterModel.ConversationClothing clothing)
    {
        Action<float, float, double>? animateFace = null;
        Action<Func<int, Vector3?>?>? setGazeTarget = null;

        CharacterConversationAnimation? animation = previousModel.GetNodeOrNull<CharacterConversationAnimation>("ConversationAnimation");
        int clip = animation?.CurrentClip ?? previousModel.GetMeta("preview_clip").AsInt32();

        CharacterModel.BuildResult rebuilt = CharacterModel.Build(wardrobe.Member, wardrobe.UseCase, clothing.Footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, clip, bindFaceAnimation: animate => animateFace = animate, bindGazeTarget: setter => setGazeTarget = setter, lighting: (_conversationView ?? this).PrepareLighting(false), conversation: wardrobe.Presentation with
        {
            PreviousAnimation = animation
        });

        // Outfit topology can change with the clothing state. Keep the conversation camera, voice, and playback when replacing the rig.
        rebuilt.Model.Transform = previousModel.Transform;
        _viewport.RemoveChild(previousModel);
        previousModel.QueueFree();
        _animateFace = animateFace;
        _setGazeTarget = setGazeTarget;
        _updatePalette = null;

        PartnerModels = rebuilt.Partner;
        AttachModel(rebuilt);

        if (_conversationFace is { } face)
            _changeConversationPose?.Invoke(-1, face);

        SampleConversationOpeningPose();
    }

    private sealed record ConversationWardrobe(RosterMember Member, int UseCase, CharacterModel.ConversationPresentation Presentation);
}