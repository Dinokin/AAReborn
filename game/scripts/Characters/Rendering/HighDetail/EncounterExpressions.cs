using AAReborn.Content.Original;
using System.Globalization;
using System.Text;
using AAReborn.Characters.Rendering.Shared;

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
    OutsideHit = 11,
}

internal enum EncounterExpressionAction
{
    None = 0,
    Kiss = 1,
    Lick = 2,
    Oral = 3,
    Caress = 4,
}

internal sealed class EncounterExpressions(byte[] states, byte[] voices)
{
    private readonly OriginalEncounterExpressions _catalog = new(states, voices);

    internal CharacterFaceExpression? SelectState(EncounterExpressionState state, EncounterExpressionAction action, EncounterExpressionCondition conditions)
    {
        var candidates = _catalog.StateRows.Where(
            stateEntry => stateEntry.State == (int)state && stateEntry.Action == (int)action && (stateEntry.Conditions & conditions) == stateEntry.Conditions).ToArray();
        if (candidates.Length == 0)
        {
            candidates = _catalog.StateRows.Where(
                stateEntry => stateEntry.State == (int)state && stateEntry.Action == (int)EncounterExpressionAction.None && (stateEntry.Conditions & conditions) == stateEntry.Conditions).ToArray();
        }
        if (candidates.Length == 0)
        {
            return null;
        }
        var selectedConditions = candidates.Max(
            stateEntry => stateEntry.Conditions);
        var matching = candidates.Where(
            stateEntry => stateEntry.Conditions == selectedConditions).ToArray();
        int selected = Random.Shared.Next(matching.Length);

        return ToExpression(matching[selected].Face);
    }

    internal CharacterFaceExpression? SelectVoice(int voiceId)
    {
        var matching = _catalog.VoiceRows.Where(
            voiceEntry => voiceEntry.VoiceId == voiceId).ToArray();
        if (matching.Length == 0)
            return null;

        int selected = Random.Shared.Next(matching.Length);

        return ToExpression(matching[selected].Face);
    }

    private static CharacterFaceExpression ToExpression(OriginalEncounterExpressions.FaceEntry face)
    {
        const float maximumOpenness = 9;
        return new(face.Eyes, maximumOpenness, face.Mouth, face.MouthMaximum, false)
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
