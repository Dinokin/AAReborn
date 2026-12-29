using AAReborn.Gameplay.Actions.Dialogue;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    internal bool PublicSlapCompleted => _session.PublicSlapCompleted;

    internal void ConfigurePublicSlap(CampusScreen.PendingConversationPartner? prepared)
    {
        _session.ConfigurePublicSlap();

        if (prepared is null)
            return;

        _dialogue = prepared.SlapDialogue!;
        PreparedPartner = prepared.Preparation.ReadyModels;
        prepared.TransferOpening(_preview);
    }

    private bool StartPublicSlap()
    {
        if (!_session.PublicSlap)
            return false;

        if (!_session.StartPublicSlap())
        {
            Closed?.Invoke();

            return true;
        }

        CampusConversationLine[] lines = _dialogue.PublicSlap(_session.Partner);
        DisplayParticipant(_preview, _session.Partner, lines.FirstOrDefault().Clip);
        BeginLines(Phase.PublicReactionReply, lines);

        return true;
    }

    private bool TickPublicSlap(double delta)
    {
        if (!_session.PublicSlap)
            return false;

        if (!_session.PublicSlapActive)
            return true;

        if (_remaining > 0)
        {
            _remaining -= delta;

            if (_remaining > 0)
                return true;

            if (TryDisplayNextLine())
                return true;

            delta = -_remaining;
            _remaining = 0;
        }

        if (_session.TickPublicSlap(delta, _voice.Playing))
            CompletePublicSlap();

        return true;
    }

    private void AdvancePublicSlap()
    {
        if (LineVoiceActive)
            return;

        if (TryDisplayNextLine())
            return;

        CompletePublicSlap();
    }

    private void CompletePublicSlap()
    {
        if (!_session.CompletePublicSlap())
            return;

        StopLineVoice();
        Closed?.Invoke();
    }
}