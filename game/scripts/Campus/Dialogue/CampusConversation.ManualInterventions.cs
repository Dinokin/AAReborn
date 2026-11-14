using Godot;

internal sealed partial class CampusConversation
{
    private CampusManualIntervention? _manualIntervention;
    private int _manualInterventionPhase;
    private int _manualInterventionSpeaker;
    internal CampusManualIntervention? ManualIntervention
    {
        get
        {
            return _manualIntervention;
        }
    }

    internal void ConfigureManualIntervention(CampusManualIntervention task)
    {
        _manualIntervention = task;
        _action = task.Action;
    }

    internal void StopForManualIntervention()
    {
        _voice.Stop();
        _preview.SetConversationVoice(null);
        _interruptionPreview?.SetConversationVoice(null);
    }

    private bool StartManualIntervention()
    {
        if (_manualIntervention is not { } task)
        {
            return false;
        }

        int second = task.Selected == _details.PlayerSeat ? task.Other : task.Selected;
        _preview.Display(RosterCard.PreviewMember(_details.Roster[task.Observer]), conversationClip: -1);
        _interruptionPreview!.Display(RosterCard.PreviewMember(_details.Roster[second]), conversationClip: -1);
        _preview.PlaceConversationModel(3.5f, 0);
        _interruptionPreview.PlaceConversationModel(-3.5f, 0);
        _preview.SetConversationPartner(_interruptionPreview);
        _interruptionPreview.SetConversationPartner(_preview);
        _manualInterventionPhase = 0;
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
        var task = _manualIntervention!;
        _manualInterventionSpeaker = _manualInterventionPhase switch
        {
            0 => task.Observer,
            1 => task.Selected,
            _ => task.Other
        };
        int row = task.Action == 64 ? _manualInterventionPhase == 0 ? 350 :
            351 + (_manualInterventionPhase == 1 ? task.SelectedResponse : task.OtherResponse) :
            _manualInterventionPhase == 0 ? 354 : 355;
        BeginLines(Phase.ManualInterventionReply, _dialogue.Interruption(_manualInterventionSpeaker, row));
    }

    private bool TickManualIntervention(double delta)
    {
        if (_manualIntervention is not { } task)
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
        if (_manualIntervention is not { } task || task.Completed || task.Cancelled || _voice.Playing)
        {
            return;
        }

        if (_lineIndex + 1 < _lines.Length)
        {
            DisplayLine(++_lineIndex);

            return;
        }
        //457780 skips a PC-owned Psv phase. There is no player choice or
        //generic ten-second final tail in intervention stream6.
        do
        {
            _manualInterventionPhase++;
        }
        while (_manualInterventionPhase < 3 &&
            (_manualInterventionPhase == 1 ? task.Selected : task.Other) == _details.PlayerSeat);
        if (_manualInterventionPhase < 3)
        {
            BeginManualInterventionPhase();

            return;
        }
        if (_social.CompleteManualIntervention(task, CampusSocialState.Draw))
        {
            Closed?.Invoke();
        }
    }
}
