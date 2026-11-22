using Godot;

public partial class EncounterScreen
{
    private const double AiMillisecondsPerSecond = 1000;
    private const int EncounterAiViolentTraitIndex = 18;
    private EncounterAiSequence? _encounterAi;
    private bool _aiWardrobePending;
    private bool _aiAdjustedOutfit;
    private bool _aiAdjustedUnderwear;

    private void StartEncounterAi(IReadOnlyList<EncounterStyle> styles)
    {
        if (Session.UsesEncounterAi)
            _encounterAi = new(styles, new Random(), Time.GetTicksMsec() / AiMillisecondsPerSecond);
    }

    private void TickEncounterAi(double now)
    {
        // DEVIATION: original queues buttons and sets speed during finishing; now commands wait and playback keeps its scripted speed while locked. Reason: preserve the ending animation and its effects.
        if (_encounterAi is not { } ai || _ending || _finishing || OutsideFinishEffectActive)
            return;

        if (_aiWardrobePending)
            ApplyAiWardrobe(ai);

        var previous = ai.Stage;
        if (ai.Advance(now))
        {
            if (ai.Stage == EncounterAiStage.End)
            {
                RequestEnd();

                return;
            }

            if (previous == EncounterAiStage.Finish && ai.FinishRepeats == 1)
                _aiAdjustedOutfit |= TryWardrobe(EncounterWardrobeControl.Outfit);

            if (ai.ChoosePosition(Session.CanSelectPosition) is { } style && TryPosition(style))
            {
                bool looping = style.Category < (int)EncounterStyleCategory.CaressClimax;
                SetEncounterControlPhase(looping, locked: !looping);
            }

            if (_encounterAi is not null && ai.Stage is (EncounterAiStage.Opening or EncounterAiStage.Main))
            {
                _aiWardrobePending = true;
                ApplyAiWardrobe(ai);
            }
        }

        if (_encounterAi is not null && !_finishing)
            _speed = ai.PlaybackSpeed(now, _speed, Session.Initiator.Actor.HasTrait(EncounterAiViolentTraitIndex));
    }

    private void ApplyAiWardrobe(EncounterAiSequence ai)
    {
        if (_finishing)
            return;

        _aiWardrobePending = false;
        switch (ai.Stage)
        {
            case EncounterAiStage.Opening:
                if (ai.Repetition == 0)
                    TryWardrobe(EncounterWardrobeControl.Shoes);
                else if (ai.Repetition == 1)
                    AdjustAiUnderwear();
                break;
            case EncounterAiStage.Main:
                if (ai.Repetition != 0)
                    break;

                if (!_aiAdjustedOutfit)
                    _aiAdjustedOutfit = TryWardrobe(EncounterWardrobeControl.Outfit);
                AdjustAiUnderwear();
                break;
            case EncounterAiStage.Intro or EncounterAiStage.Mixed or EncounterAiStage.Finish or EncounterAiStage.End:
                break;
            default:
                throw new InvalidOperationException("Unknown encounter AI wardrobe stage.");
        }
    }

    private void AdjustAiUnderwear()
    {
        if (!_aiAdjustedUnderwear)
            _aiAdjustedUnderwear = TryWardrobe(EncounterWardrobeControl.Underwear);
    }
}
