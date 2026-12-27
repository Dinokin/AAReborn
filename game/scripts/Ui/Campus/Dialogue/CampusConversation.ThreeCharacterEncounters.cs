using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions.Dialogue;
using Godot;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int ThreeCharacterBackdropLayer = 1;
    private string _encounterPhaseCaption = "";

    private void ShowThreeCharacterBackdrop()
    {
        var backdrop = new ColorRect
        {
            Name = "ThreeCharacterBackdrop",
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MoveChild(backdrop, ThreeCharacterBackdropLayer);
        _preview.Hide();
        _interruptionPreview?.Hide();
    }

    private void SayEncounterInterruptionPhase(int speakerSeat, int scriptRow, int? contestWinner = null, bool contestChallenge = false)
    {
        if (speakerSeat == _details.PlayerSeat)
        {
            AdvanceEncounterInterruption();

            return;
        }

        int personality = _details.Roster[speakerSeat].Personality;
        EncounterPhaseScript script = _dialogue.ReadEncounterPhaseScript(personality, scriptRow);

        if (script.Lines.Length == 0)
        {
            AdvanceEncounterInterruption();

            return;
        }

        if (contestWinner is { } winner)
            ApplyContestDecisionPresentation(speakerSeat, winner, _session.EncounterInterruption!.TargetSeat, script.Lines);

        if (contestChallenge)
            SetContestGaze(script.Lines);

        IEnumerable<string> captions = OriginalEncounterDialogue.PhaseCaptions(script.Captions);
        _encounterPhaseCaption = string.Join('\n', captions);
        _encounterInterruptionSpeaker = speakerSeat;
        _phase = Phase.EncounterInterruptionReply;
        _lineIndex = 0;
        _lines = script.Lines;
        _categories.Hide();
        _actions.Hide();
        DisplayLine(_lineIndex);
    }

    private void TickEncounterInterruptionVoices(double delta)
    {
        if (_session.InterruptionComplete || _voice.Playing)
            return;

        _remaining -= delta;

        if (_remaining > 0)
            return;

        if (!TryDisplayNextLine())
            AdvanceEncounterInterruptionMessage();
    }

    private void AdvanceEncounterInterruptionMessage()
    {
        if (_session.WaitingForDecision && _remaining > 0)
            return;

        StopLineVoice();
        AdvanceEncounterInterruption();
    }
}