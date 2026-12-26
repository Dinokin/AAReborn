using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal readonly record struct PhotoFaceSettings(CharacterFaceExpression Expression, float LeftEye, float RightEye, float Mouth, float Tongue)
{
    internal const int MaximumEyeOpening = 18;
    internal static PhotoFaceSettings Neutral => new(CharacterPreview.NeutralPhotoFace(), 9, 9, 0, 0);

    internal PhotoFaceSettings FromPose(AauPhotoFace? face)
    {
        if (face is null)
            return this with
            {
                Expression = Expression with
                {
                    PhotoGazeDegrees = Vector2.Zero,
                    PhotoRightGazeDegrees = null
                }
            };

        var limit = (Vector2)PhotoExpression.GazeLimitDegrees;

        CharacterFaceExpression expression = Expression with
        {
            Eyes = Math.Clamp(face.Eye, 0, PhotoExpression.EyeExpressions.Length - 1),
            Brow = Math.Max(0, face.Brow) % PhotoExpression.BrowExpressionCount,
            Mouth = Math.Clamp(face.Mouth, 0, PhotoExpression.MouthExpressions.Length - 1),
            Blush = Math.Clamp(face.Blush / 9, 0, 1),
            BlushLines = Math.Clamp(face.BlushLines / 9, 0, 1),
            TearMode = Math.Clamp(face.Tears, 0, (int)CharacterFaceEffects.TearMode.TearsAndShimmer),
            PhotoGazeDegrees = face.GazeDegrees.Clamp(-limit, limit),
            PhotoRightGazeDegrees = null,
            PhotoTongueSample = face.TongueSample is { } sample ? Math.Clamp(sample, 0, 9) : null
        };

        return new PhotoFaceSettings(expression, Math.Clamp(face.EyeOpen, 0, MaximumEyeOpening), Math.Clamp(face.RightEyeOpen ?? face.EyeOpen, 0, MaximumEyeOpening), Math.Clamp(face.ExtendedMouthOpen ?? face.MouthOpen, 0, 18), Math.Clamp(face.Tongue, 0, 9));
    }

    internal AauPhotoFace ToPose() => new(Expression.Eyes, LeftEye, Expression.Brow, Expression.Mouth, Math.Min(9, Mouth), Expression.Blush * 9, Expression.TearMode, Tongue)
    {
        RightEyeOpen = RightEye != LeftEye ? RightEye : null,
        GazeDegrees = Expression.PhotoGazeDegrees,
        BlushLines = Expression.BlushLines * 9,
        ExtendedMouthOpen = Mouth > 9 ? Mouth : null,
        TongueSample = Expression.PhotoTongueSample
    };
}