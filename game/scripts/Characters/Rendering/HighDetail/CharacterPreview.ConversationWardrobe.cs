using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Modules;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    internal void ApplyConversationWardrobe(AauAppearanceWardrobeChange change)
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

        CharacterConversationAnimation? animation = previousModel.GetNodeOrNull<CharacterConversationAnimation>("ConversationAnimation");
        int clip = animation?.CurrentClip ?? previousModel.GetMeta("preview_clip").AsInt32();

        CharacterModel.ConversationPresentation presentation = wardrobe.Presentation with
        {
            Clothing = clothing
        };

        Action<float, float, double>? animateFace = null;
        Action<Func<int, Vector3?>?>? setGazeTarget = null;
        CharacterModel.BuildResult rebuilt;

        try
        {
            rebuilt = CharacterModel.Build(wardrobe.Member, wardrobe.UseCase, clothing.Footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, clip, bindFaceAnimation: animate => animateFace = animate, bindGazeTarget: setter => setGazeTarget = setter, lighting: (_conversationView ?? this).PrepareLighting(false), conversation: presentation with
            {
                PreviousAnimation = animation
            });
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            return;
        }

        // Outfit topology can change with the clothing state. Keep the conversation camera, voice, and playback when replacing the rig.
        rebuilt.Model.Transform = previousModel.Transform;
        _viewport.RemoveChild(previousModel);
        previousModel.QueueFree();
        _animateFace = animateFace;
        _setGazeTarget = setGazeTarget;
        _updatePalette = null;

        _conversationWardrobe = wardrobe with
        {
            Presentation = presentation
        };

        PartnerModels = rebuilt.Partner;
        AttachModel(rebuilt);

        if (_conversationFace is { } face)
            _changeConversationPose?.Invoke(-1, face);

        SampleConversationOpeningPose();
        UpdateConversationViewport();
    }

    private sealed record ConversationWardrobe(RosterMember Member, int UseCase, CharacterModel.ConversationPresentation Presentation);
}