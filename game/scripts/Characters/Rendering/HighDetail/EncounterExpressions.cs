using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;

namespace AAReborn.Characters.Rendering.HighDetail;

internal enum EncounterExpressionState
{
    Neutral = 0,
    Intro = 1,
    Insertion = 2,
    Action = 3,
    SelfBefore = 4,
    PartnerBefore = 5,
    Climax = 6,
    Internal = 7,
    Oral = 8,
    Recovery = 9,
    OutsideWait = 10,
    OutsideHit = 11
}

internal enum EncounterExpressionAction
{
    None = 0,
    Kiss = 1,
    Lick = 2,
    Oral = 3,
    Caress = 4
}

internal sealed class EncounterExpressions(byte[] states, byte[] voices)
{
    private readonly OriginalEncounterExpressions _catalog = new(states, voices);

    internal CharacterFaceExpression? SelectState(EncounterExpressionState state, EncounterExpressionAction action, EncounterExpressionCondition conditions)
    {
        List<OriginalEncounterExpressions.FaceEntry>? matching = _catalog.StateFaces((int)state, (int)action, conditions);

        if (matching is null && action != EncounterExpressionAction.None)
            matching = _catalog.StateFaces((int)state, (int)EncounterExpressionAction.None, conditions);

        return matching is null ? null : ToExpression(matching[Random.Shared.Next(matching.Count)]);
    }

    internal CharacterFaceExpression? SelectVoice(int voiceId) => _catalog.VoiceFaces.TryGetValue(voiceId, out List<OriginalEncounterExpressions.FaceEntry>? matching) ? ToExpression(matching[Random.Shared.Next(matching.Count)]) : null;

    private static CharacterFaceExpression ToExpression(OriginalEncounterExpressions.FaceEntry face)
    {
        const float maximumOpenness = 9;

        return new CharacterFaceExpression(face.Eyes, maximumOpenness, face.Mouth, face.MouthMaximum, false)
        {
            Brow = face.Brow,
            NarrowEyes = face.NarrowEyes,
            TimedMouthStart = face.TimedMouth ? CharacterFaceAnimation.TimedMouthStart(face.Mouth) : null,
            MouthMinimum = face.MouthMinimum,
            MouthWidthMinimum = face.MouthWidthMinimum,
            MouthWidthMaximum = face.MouthWidthMaximum
        };
    }
}