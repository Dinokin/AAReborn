using Godot;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private enum EncounterInputMode
    {
        Manual,
        Ai,
        AiExitLocked
    }

    private const double AiMillisecondsPerSecond = 1000;
    private const int EncounterAiViolentTraitIndex = 18;
    private EncounterAiSequence? _encounterAi;
    private readonly EncounterAiSequence.WardrobeAdjustments _aiWardrobe = new();
    private bool _aiWardrobePending;
    private EncounterInputMode _appliedInputMode;

    private bool UsesEncounterAi => CurrentEncounterInputMode() != EncounterInputMode.Manual;

    private EncounterInputMode CurrentEncounterInputMode()
    {
        if (!EncounterAiOptions.MasterEnabled || (!Session.UsesEncounterAi && _modules?.EncounterAiRequested != true))
            return EncounterInputMode.Manual;

        return _modules?.EncounterExitLocked == false ? EncounterInputMode.Ai : EncounterInputMode.AiExitLocked;
    }

    private void SynchronizeEncounterAi()
    {
        if (_ending)
            return;

        var mode = CurrentEncounterInputMode();
        if (_appliedInputMode == mode)
            return;

        if (mode != EncounterInputMode.Manual)
        {
            _encounterAi ??= new(_styles, new Random(), Time.GetTicksMsec() / AiMillisecondsPerSecond);
            _paused = false;
        }

        _appliedInputMode = mode;
        RefreshPlayerEndButton();
        _refreshEncounterControls?.Invoke();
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

            ai.ApplyWardrobeAfterTransition(previous, _aiWardrobe, TryWardrobe);

            if (ai.ChoosePosition(Session.CanSelectPosition) is { } style)
                ChangePosition(style, _swapped, recordStyle: true);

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
        ai.ApplyWardrobe(_aiWardrobe, TryWardrobe);
    }
}
