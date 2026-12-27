using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    internal CampusManualIntervention? ManualIntervention => _session.ManualIntervention;

    internal void ConfigureManualIntervention(CampusManualIntervention task)
    {
        _session.ConfigureManualIntervention(task);
    }

    internal void StopForManualIntervention()
    {
        StopLineVoice();
        _preview.SetConversationVoice(null);
        _interruptionPreview?.SetConversationVoice(null);
    }

    private bool StartManualIntervention()
    {
        if (!_session.IsManualIntervention)
            return false;

        DisplayParticipant(_preview, _session.ManualIntervention!.Observer, NoInterruptionClip);
        DisplayParticipant(_interruptionPreview!, _session.ManualInterventionPartner, NoInterruptionClip);
        _preview.PlaceConversationModel(InterruptionModelOffset, 0);
        _interruptionPreview!.PlaceConversationModel(-InterruptionModelOffset, 0);
        BeginManualInterventionPhase();
        _session.InitializeManualIntervention(_lines.Length > 0);

        return true;
    }

    private void BeginManualInterventionPhase()
    {
        CampusConversationLine[] interventionLines = _dialogue.ManualIntervention(_session.ManualIntervention!, _session.ManualInterventionSpeaker);
        BeginLines(Phase.ManualInterventionReply, interventionLines);
    }

    private bool TickManualIntervention(double delta)
    {
        if (!_session.IsManualIntervention)
            return false;

        if (!_session.ManualInterventionActive)
            return true;

        if (_remaining > 0)
        {
            _remaining -= delta;

            if (_remaining > 0)
                return true;
        }

        if (_voice.Playing)
            return true;

        AdvanceManualIntervention();

        return true;
    }

    private void AdvanceManualIntervention()
    {
        if (!_session.ManualInterventionActive || LineVoiceActive)
            return;

        if (TryDisplayNextLine())
            return;

        switch (_session.AdvanceManualIntervention())
        {
            case CampusInterruptionCueKind.Speech:
                BeginManualInterventionPhase();

                break;
            case CampusInterruptionCueKind.Complete:
                Closed?.Invoke();

                break;
            case CampusInterruptionCueKind.Wait:
                break;
            default:
                throw new InvalidOperationException();
        }
    }
}