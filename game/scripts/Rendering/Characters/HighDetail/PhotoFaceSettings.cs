using AAReborn.Formats.AA2U;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail;

internal readonly record struct PhotoFaceSettings(CharacterFaceExpression Expression, float LeftEye, float RightEye, float Mouth, float Tongue)
{
    internal const int EyeExpressionCount = 8;
    internal const int BrowExpressionCount = 7;
    internal const int MouthExpressionCount = 19;
    internal const int MaximumEyeOpening = 18;

    // AA2's gaze pivots sit behind the irises. Larger angles move them outside the eyelids.
    internal static readonly Vector2I GazeLimitDegrees = new(8, 5);

    internal static CharacterFaceExpression NeutralExpression => new(0, CharacterFaceAnimation.OpennessCap, 0, CharacterFaceAnimation.OpennessCap, false);
    internal static PhotoFaceSettings Neutral => new(NeutralExpression, 9, 9, 0, 0);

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

        var limit = (Vector2)GazeLimitDegrees;

        CharacterFaceExpression expression = Expression with
        {
            Eyes = Math.Clamp(face.Eye, 0, EyeExpressionCount - 1),
            Brow = Math.Max(0, face.Brow) % BrowExpressionCount,
            Mouth = Math.Clamp(face.Mouth, 0, MouthExpressionCount - 1),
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