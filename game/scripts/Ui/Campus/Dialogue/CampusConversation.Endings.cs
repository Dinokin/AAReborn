using Godot;
using AAReborn.Characters;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int GameEndingDialogueRowOffset = 339;
    private const double GameEndingDialogueTimeout = 10;
    private int? _gameEndingActionId;
    private Action? _gameEndingFinished;
    private double _gameEndingElapsed;
    private bool _gameEndingComplete;

    internal void ConfigureGameEnding(int actionId, Action finished)
    {
        _gameEndingActionId = actionId;
        _session.Action = actionId;
        _gameEndingFinished = finished;
    }

    private bool StartGameEnding()
    {
        if (_gameEndingActionId is not { } actionId)
        {
            return false;
        }

        int endingDialogueRow = actionId + GameEndingDialogueRowOffset;
        var lines = _dialogue.Interruption(_session.Partner, endingDialogueRow);
        var card = GameplayCard(_preview, _session.Partner);
        int? clip = lines.Length == 0 ? NoInterruptionClip : lines[0].Clip;
        _preview.Display(card, conversationClip: clip);
        BeginLines(Phase.Reply, lines);

        return true;
    }

    private bool TickGameEnding(double delta)
    {
        if (_gameEndingActionId is null)
        {
            return false;
        }
        if (_gameEndingComplete)
        {
            return true;
        }

        if (!_voice.Playing && _lineIndex + 1 < _lines.Length)
        {
            _lineIndex++;
            DisplayLine(_lineIndex);

            return true;
        }
        if (_lineIndex + 1 >= _lines.Length)
        {
            _gameEndingElapsed += delta;
            if (_gameEndingElapsed >= GameEndingDialogueTimeout && !_voice.Playing)
            {
                AdvanceGameEnding();
            }
        }

        return true;
    }

    private void AdvanceGameEnding()
    {
        if (_gameEndingComplete)
        {
            return;
        }

        _gameEndingComplete = true;
        _voice.Stop();
        _gameEndingFinished!.Invoke();
    }

    internal void AdvanceTerminalMessage()
    {
        if (_gameEndingActionId is not null)
        {
            AdvanceGameEnding();
        }
        else
        {
            AdvanceTeacherDismissal();
        }
    }
}
