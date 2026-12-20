using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const double AiMillisecondsPerSecond = 1000;
    private EncounterInputMode _appliedInputMode;
    private EncounterAiSequence? _encounterAi;

    private bool UsesEncounterAi => Session.InputMode() != EncounterInputMode.Manual;

    private void SynchronizeEncounterAi()
    {
        if (Session.Ending)
            return;

        EncounterInputMode mode = Session.InputMode();

        if (_appliedInputMode == mode)
            return;

        if (mode != EncounterInputMode.Manual)
        {
            _encounterAi ??= new EncounterAiSequence(_styles, new Random(), Time.GetTicksMsec() / AiMillisecondsPerSecond);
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

        EncounterAiStage previous = ai.Stage;

        if (ai.Advance(now))
        {
            if (ai.Stage == EncounterAiStage.End)
            {
                RequestEnd();

                return;
            }

            ai.ApplyTransitionWardrobe(previous, TryWardrobe);

            if (ai.ChoosePosition(Session.CanSelectPosition) is { } style)
                ChangePosition(style, Session.RequestedRoleSwap, true);

            if (_encounterAi is not null)
                ai.ScheduleStageWardrobe(Session.Finishing, TryWardrobe);
        }

        if (_encounterAi is not null && !Session.Finishing)
            _clock.Speed = ai.PlaybackSpeed(now, _clock.Speed, Session.HasViolentInitiator);
    }
}