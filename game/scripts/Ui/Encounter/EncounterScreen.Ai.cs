using Godot;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const double AiMillisecondsPerSecond = 1000;
    private EncounterAiSequence? _encounterAi;
    private EncounterInputMode _appliedInputMode;

    private bool UsesEncounterAi => CurrentEncounterInputMode() != EncounterInputMode.Manual;

    private EncounterInputMode CurrentEncounterInputMode()
    {
        return Session.InputMode(_modules);
    }

    private void SynchronizeEncounterAi()
    {
        if (Session.Ending)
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
        if (_encounterAi is not { } ai || Session.Ending || Session.Finishing || OutsideFinishEffectActive)
            return;

        ai.ApplyPendingWardrobe(Session.Finishing, TryWardrobe);

        var previous = ai.Stage;
        if (ai.Advance(now))
        {
            if (ai.Stage == EncounterAiStage.End)
            {
                RequestEnd();

                return;
            }

            ai.ApplyTransitionWardrobe(previous, TryWardrobe);

            if (ai.ChoosePosition(Session.CanSelectPosition) is { } style)
                ChangePosition(style, Session.RequestedRoleSwap, recordStyle: true);

            if (_encounterAi is not null)
                ai.ScheduleStageWardrobe(Session.Finishing, TryWardrobe);
        }

        if (_encounterAi is not null && !Session.Finishing)
            _speed = ai.PlaybackSpeed(now, _speed, Session.HasViolentInitiator);
    }
}
