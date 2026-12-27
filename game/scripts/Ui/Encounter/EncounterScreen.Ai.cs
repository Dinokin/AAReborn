using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private const double AiMillisecondsPerSecond = 1000;
    private EncounterAiCommands? _aiCommands;

    private bool UsesEncounterAi => Session.InputMode() != EncounterInputMode.Manual;

    private void SynchronizeEncounterAi()
    {
        if (Session.Ending || IsInterruptionActive)
            return;

        EncounterInputMode mode = Session.InputMode();

        if (Session.AppliedInputMode == mode)
            return;

        Session.SynchronizeAi(mode, _styles, Time.GetTicksMsec() / AiMillisecondsPerSecond);

        if (mode == EncounterInputMode.Manual)
        {
            int queued = _pendingActions.Count;

            for (int remaining = queued; remaining > 0; remaining--)
            {
                PendingAction action = _pendingActions.Dequeue();

                if (!action.Automatic)
                    _pendingActions.Enqueue(action);
            }

            if (queued != _pendingActions.Count)
                RefreshPreload();
        }
        else
        {
            _aiCommands ??= new EncounterAiCommands(RequestEnd, RequestAiPosition, TryAiWardrobe);
            _paused = false;
        }

        RefreshPlayerEndButton();
        _refreshEncounterControls?.Invoke();
    }

    private void RequestAiPosition(EncounterStyle style)
    {
        RequestPosition(style, true);
    }

    private bool TryAiWardrobe(EncounterWardrobeControl command) => TryWardrobe(command, true);
}