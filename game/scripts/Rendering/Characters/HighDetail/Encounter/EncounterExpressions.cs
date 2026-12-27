using AAReborn.Audio.Encounter;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.Shared.Face;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal readonly record struct EncounterFaceRole(EncounterStyle Style, bool Primary)
{
    internal EncounterExpressionAction Action()
    {
        string parts = Style.Parts(Primary);

        if (parts.Contains('咥'))
            return EncounterExpressionAction.Oral;

        if (parts.Contains('舐'))
            return EncounterExpressionAction.Lick;

        if (parts.Contains('撫'))
            return EncounterExpressionAction.Caress;

        return Style.AllowsKiss ? EncounterExpressionAction.Kiss : EncounterExpressionAction.None;
    }

    internal EncounterExpressionState State(EncounterEndingPhase phase, EncounterExpressionAction action)
    {
        if (Style.Category < (int)EncounterStyleCategory.CaressClimax)
            return EncounterExpressionState.Action;

        string roles = Style.ClimaxRoles;
        bool selfClimax = roles.Contains('両') || roles.Contains(Primary ? '責' : '受');

        return phase switch
        {
            EncounterEndingPhase.Initial => selfClimax ? EncounterExpressionState.SelfBefore : EncounterExpressionState.PartnerBefore,
            EncounterEndingPhase.Climax => selfClimax ? EncounterExpressionState.Climax : action == EncounterExpressionAction.Oral ? EncounterExpressionState.Oral : EncounterExpressionState.Internal,
            EncounterEndingPhase.Completion or EncounterEndingPhase.Recovery => EncounterExpressionState.Recovery,
            _ => throw new ArgumentOutOfRangeException(nameof(phase))
        };
    }

    internal EncounterEyeTiming Timing(EncounterEndingPhase phase, float speed)
    {
        if (Style.Category < (int)EncounterStyleCategory.CaressClimax)
            return (EncounterEyeTiming)EncounterVoiceTable.SpeedClass(speed);

        return phase switch
        {
            EncounterEndingPhase.Initial => EncounterEyeTiming.BeforeClimax,
            EncounterEndingPhase.Climax => EncounterEyeTiming.Climax,
            EncounterEndingPhase.Completion => EncounterEyeTiming.Completion,
            EncounterEndingPhase.Recovery => EncounterEyeTiming.Recovery,
            _ => throw new ArgumentOutOfRangeException(nameof(phase))
        };
    }
}

internal sealed class EncounterExpressions(int gender, bool includeVoices = false)
{
    private readonly OriginalEncounterExpressions _catalog = OriginalEncounterExpressions.Load(gender, includeVoices);

    internal CharacterFaceExpression? SelectState(EncounterExpressionState state, EncounterExpressionAction action, EncounterExpressionCondition conditions, Random? random = null)
    {
        List<OriginalEncounterExpressions.FaceEntry>? matching = _catalog.StateFaces(state, action, conditions);

        if (matching is null && action != EncounterExpressionAction.None)
            matching = _catalog.StateFaces(state, EncounterExpressionAction.None, conditions);

        return matching is null ? null : ToExpression(matching[(random ?? Random.Shared).Next(matching.Count)]);
    }

    internal CharacterFaceExpression? SelectVoice(int voiceId) => _catalog.VoiceFaces.TryGetValue(voiceId, out List<OriginalEncounterExpressions.FaceEntry>? matching) ? ToExpression(matching[Random.Shared.Next(matching.Count)]) : null;

    private static CharacterFaceExpression ToExpression(OriginalEncounterExpressions.FaceEntry face) => new(face.Eyes, CharacterFaceAnimation.MaximumOpenness, face.Mouth, face.MouthMaximum, false)
    {
        Brow = face.Brow,
        NarrowEyes = face.NarrowEyes,
        TimedMouthStart = face.TimedMouth ? CharacterFaceAnimation.TimedMouthStart(face.Mouth) : null,
        MouthMinimum = face.MouthMinimum,
        MouthWidthMinimum = face.MouthWidthMinimum,
        MouthWidthMaximum = face.MouthWidthMaximum
    };
}