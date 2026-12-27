using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const int NeutralExpressionIndex = 0;

    internal static CardRenderPose ReadCardPose(RosterMember member, bool portrait)
    {
        using var assetContext = new Assets.CharacterAssetContext(member);
        byte[] cardBytes = member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        int personality = member.Personality;
        int height = RosterCard.ReadStoredCampusHeight(cardBytes);
        Assets assets = Assets.Instance;

        if (assets.Personalities.Find(personality) is not { CardPose: { } clip } definition)
            throw new InvalidDataException($"Missing card pose for personality {personality}.");

        if (!CharacterPose.IsClipIndex(clip))
            throw new InvalidDataException("Invalid card pose clip.");

        string cameraName = FormattableString.Invariant($"e{(portrait ? 1 : 0):D2}_{personality:D2}_{height:D2}.icf");
        byte[]? cameraBytes = assets.ReadMember(definition.PresentationPack ?? Maker, cameraName);

        if (cameraBytes is null || CharacterConversationCamera.Read(cameraBytes) is not { } camera || camera.Fov <= 0 || camera.Fov >= Mathf.Pi)
            throw new InvalidDataException($"Missing or invalid card camera '{cameraName}'.");

        // Save resets the face (4360D0) and freezes its expression clock. The cover applies its eye selector immediately.
        var face = new CharacterFaceExpression(portrait ? NeutralExpressionIndex : definition.Face.Eyes, definition.Face.EyeOpenness, NeutralExpressionIndex, 0, false)
        {
            Brow = definition.Face.Brow,
            UseRestoredCardBrow = portrait
        };

        return new CardRenderPose(clip, face, camera);
    }

    internal sealed record CardRenderPose(int Clip, CharacterFaceExpression Face, CharacterConversationCamera Camera);
}