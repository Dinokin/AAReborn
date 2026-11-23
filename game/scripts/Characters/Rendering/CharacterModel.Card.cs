using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    internal sealed record CardRenderPose(int Clip, CharacterFaceExpression Face, CharacterConversationCamera Camera);
    private const int MaleBodyTypeOffset = 0x429;
    private const int NativeHeightOffset = 0x42a;
    private const int NeutralExpressionIndex = 0;

    internal static CardRenderPose ReadCardPose(CharacterCard selected, bool portrait)
    {
        var cardBytes = selected.Member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        int previewLength = RosterCard.PreviewLength(cardBytes);
        int personality = selected.Member.Personality;
        int height = cardBytes[previewLength + NativeHeightOffset];
        var assets = Assets.Instance;
        if (assets.ReadCreatorPersonality(personality) is not { CardPose: { } clip } definition)
            throw new InvalidDataException($"Missing card pose for personality {personality}.");
        if (!CharacterPose.IsClipIndex(clip))
            throw new InvalidDataException("Invalid card pose clip.");

        string cameraName = FormattableString.Invariant($"e{(portrait ? 1 : 0):D2}_{personality:D2}_{height:D2}.icf");
        var cameraBytes = assets.ReadMember(definition.PresentationPack ?? Maker, cameraName);
        if (cameraBytes is null || CharacterConversationCamera.Read(cameraBytes) is not { } camera || camera.Fov <= 0 || camera.Fov >= Mathf.Pi)
            throw new InvalidDataException($"Missing or invalid card camera '{cameraName}'.");

        // Save resets the face (4360D0) and freezes its expression clock. The cover applies its eye selector immediately.
        var face = new CharacterFaceExpression(
            portrait ? NeutralExpressionIndex : definition.Face.Eyes,
            definition.Face.EyeOpenness,
            NeutralExpressionIndex,
            0,
            false)
        {
            Brow = definition.Face.Brow,
            UseRestoredCardBrow = portrait
        };

        return new(clip, face, camera);
    }
}
