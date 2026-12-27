using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;
using Godot;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private Control? _incomingChoices;

    internal void ConfigureIncoming(NpcPlan proposal, int initiator)
    {
        _session.ConfigureIncoming(proposal, initiator);
    }

    private bool StartIncoming()
    {
        if (!_session.Incoming)
            return false;

        CampusConversationLine[] question = _session.BeginIncoming(RoomId, _dialogue);
        BeginPartnerLines(Phase.IncomingQuestion, question);

        return true;
    }

    private void AdvanceIncoming()
    {
        if (_phase == Phase.IncomingQuestion && _session.TryBeginGust(!LineVoiceActive))
        {
            StartGust();

            return;
        }

        if (_session.FinishIncoming(_phase == Phase.IncomingReply, RoomId))
        {
            Closed?.Invoke();

            return;
        }

        StopLineVoice();
        _phase = Phase.IncomingChoice;
        _session.WaitForTalkChoice();
        _session.ResetIncomingTimer();

        bool deaf = _session.CanPardon;

        _incomingChoices = new Control
        {
            Name = "IncomingChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(_incomingChoices);
        UiLayout.CenterFrame(_incomingChoices);

        bool fight = _session.Action == (int)CampusAction.Fight;
        AddIncomingChoice(fight ? DialogueAnswer.Fight : DialogueAnswer.Yes, CampusResponse.Accepted);
        AddIncomingChoice(fight ? DialogueAnswer.Avoid : DialogueAnswer.No, CampusResponse.Refused);

        if (deaf)
            AddIncomingChoice(DialogueAnswer.Pardon, CampusResponse.Pardon);
    }

    private void AddIncomingChoice(DialogueAnswer answer, CampusResponse response)
    {
        CampusChoices.Answer(_incomingChoices!, answer).Pressed += Select;

        void Select()
        {
            if (_phase == Phase.IncomingChoice)
                _session.QueueIncomingAnswer(response);
        }
    }

    private bool TickIncoming(double delta)
    {
        if (_phase != Phase.IncomingChoice)
            return false;

        if (_session.TickIncoming(delta) is { } response)
            ResolveIncoming(response);

        return true;
    }

    private void ResolveIncoming(int response)
    {
        response = (int)_session.ChooseIncomingReply((CampusResponse)response, () => EncounterAiOptions.MasterEnabled);

        _incomingChoices!.Hide();
        _session.ResetIncomingTimer();
        CueRequested?.Invoke(CampusCue.Confirm);
        CampusConversationLine[]? reply = _session.ResolveIncoming(ActionContext(), (CampusResponse)response, _dialogue, ActionResolved);

        if (reply is null)
            Closed?.Invoke();
        else
            BeginLines(Phase.IncomingReply, reply);
    }
}