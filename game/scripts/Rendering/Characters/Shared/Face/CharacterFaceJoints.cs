using static AAReborn.Rendering.Characters.Shared.Face.CharacterFaceAnimation.Side;

namespace AAReborn.Rendering.Characters.Shared.Face;

internal static class CharacterFaceJoints
{
    private const char MaximumNumberedFrame = '3';

    internal static ExpressionBoneKind? ExpressionKind(string name)
    {
        if (name.EndsWith("_J_sita00", StringComparison.Ordinal) || name.EndsWith("_J_kuti", StringComparison.Ordinal))
            return ExpressionBoneKind.Mouth;

        return name.AsSpan() switch
        {
            [.., '_', 'O', '_', 'm', 'e', 'L' or 'R', >= '0' and <= MaximumNumberedFrame] => ExpressionBoneKind.Eye,
            [.., '_', 'O', '_', 'm', 'e', 'h', 'i', 'L' or 'R', >= '0' and <= MaximumNumberedFrame] => ExpressionBoneKind.Highlight,
            _ => null
        };
    }

    internal static CharacterFaceAnimation.Side? GazeSide(string name)
    {
        if (name.EndsWith("_N_kansokuL", StringComparison.Ordinal) || name.EndsWith("_N_sisenL", StringComparison.Ordinal))
            return Left;

        if (name.EndsWith("_N_kansokuR", StringComparison.Ordinal) || name.EndsWith("_N_sisenR", StringComparison.Ordinal))
            return Right;

        return null;
    }

    internal enum ExpressionBoneKind
    {
        Mouth = 0,
        Eye = 1,
        Highlight = 2
    }
}