using AAReborn.Characters.Rendering;
using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int ConversationInterventionOpeningRow = 350;
    private const int FightInterventionOpeningRow = 354;
    private const int FightInterventionResponseRow = 355;

    private enum ManualInterventionPhase
    {
        Observer = 0,
        Selected = 1,
        OtherParticipant = 2,
        Complete = 3,
    }
    private ManualInterventionPhase _manualInterventionPhase;
    private int _manualInterventionSpeaker;
    internal CampusManualIntervention? ManualIntervention => _session.ManualIntervention;

    internal void ConfigureManualIntervention(CampusManualIntervention task)
    {
        if (_session.ConfigureManualIntervention(task) is { } contest)
            _encounterInterruption = contest;
    }

    internal void StopForManualIntervention()
    {
        EndAauPlayerDialogue();
        _voice.Stop();
        _preview.SetConversationVoice(null);
        _interruptionPreview?.SetConversationVoice(null);
    }

    private bool StartManualIntervention()
    {
        if (_session.ManualIntervention is not { ActionId: not (int)CampusAction.ContestConversation } task)
        {
            return false;
        }

        int secondPreviewSeat = task.Selected == _details.PlayerSeat ? task.OtherSeat : task.Selected;
        CharacterPreview observerPreview = _preview;
        CharacterRenderCard observerCard = GameplayCard(observerPreview, task.Observer);
        observerPreview.Display(observerCard, conversationClip: NoInterruptionClip);
        var interruptionMember = GameplayCard(_interruptionPreview!, secondPreviewSeat);
        _interruptionPreview!.Display(interruptionMember, conversationClip: NoInterruptionClip);
        _preview.PlaceConversationModel(InterruptionModelOffset, 0);
        _interruptionPreview.PlaceConversationModel(-InterruptionModelOffset, 0);
        _preview.SetConversationPartner(_interruptionPreview);
        _interruptionPreview.SetConversationPartner(_preview);
        _manualInterventionPhase = ManualInterventionPhase.Observer;
        BeginManualInterventionPhase();
        //4571B0 computes588840 after the Act records initialize; it does not
        //roll an incoming Yes/No response or apply the final effects here.
        if (_lines.Length > 0)
        {
            _social.InitializeManualInterventionResponses(task);
        }

        return true;
    }

    private void BeginManualInterventionPhase()
    {
        var task = _session.ManualIntervention!;
        _manualInterventionSpeaker = _manualInterventionPhase switch
        {
            ManualInterventionPhase.Observer => task.Observer,
            ManualInterventionPhase.Selected => task.Selected,
            ManualInterventionPhase.OtherParticipant or ManualInterventionPhase.Complete => task.OtherSeat,
            _ => task.OtherSeat
        };
        int interventionDialogueRow = task.ActionId == (int)CampusAction.ConversationIntervention ? _manualInterventionPhase == ManualInterventionPhase.Observer ? ConversationInterventionOpeningRow :
            CampusConversationSession.ConversationInterventionResponseRow + (_manualInterventionPhase == ManualInterventionPhase.Selected ? task.SelectedResponse : task.OtherResponse) :
            _manualInterventionPhase == ManualInterventionPhase.Observer ? FightInterventionOpeningRow : FightInterventionResponseRow;
        global::AAReborn.Gameplay.Actions.Dialogue.CampusConversationLine[] interventionLines = _dialogue.Interruption(_manualInterventionSpeaker, interventionDialogueRow);
        BeginLines(Phase.ManualInterventionReply, interventionLines);
    }

    private bool TickManualIntervention(double delta)
    {
        if (_session.ManualIntervention is not { ActionId: not (int)CampusAction.ContestConversation } task)
        {
            return false;
        }

        if (task.Completed || task.Cancelled)
        {
            return true;
        }

        if (_remaining > 0)
        {
            _remaining -= delta;
            if (_remaining > 0)
            {
                return true;
            }
        }
        if (_voice.Playing)
        {
            return true;
        }

        AdvanceManualIntervention();

        return true;
    }

    private void AdvanceManualIntervention()
    {
        if (_session.ManualIntervention is not { ActionId: not (int)CampusAction.ContestConversation } task || task.Completed || task.Cancelled || _voice.Playing)
        {
            return;
        }

        if (_lineIndex + 1 < _lines.Length)
        {
            int nextLineIndex = ++_lineIndex;
            DisplayLine(nextLineIndex);

            return;
        }
        //457780 skips a PC-owned Psv phase. There is no player choice or
        //generic ten-second final tail in intervention stream6.
        do
        {
            _manualInterventionPhase++;
        }
        while (_manualInterventionPhase < ManualInterventionPhase.Complete &&
            (_manualInterventionPhase == ManualInterventionPhase.Selected ? task.Selected : task.OtherSeat) == _details.PlayerSeat);
        if (_manualInterventionPhase < ManualInterventionPhase.Complete)
        {
            BeginManualInterventionPhase();

            return;
        }
        if (_social.CompleteManualIntervention(
            task,
            CampusSocialState.Draw))
        {
            Closed?.Invoke();
        }
    }
}
