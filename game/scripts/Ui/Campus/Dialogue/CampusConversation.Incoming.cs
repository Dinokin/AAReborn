using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private Control? _incomingChoices;

    internal void ConfigureIncoming(NpcPlan proposal, int initiator)
    {
        ConfigureIncoming(proposal.Action, initiator, proposal.AboutSeat);
        _session.MeetingRoom = proposal.OrderRoom;
        _session.DisplacedCommand = proposal.DisplacedCommand;
    }

    internal void ConfigureIncoming(int actionId, int initiator, int? subject)
    {
        _session.Incoming = true;
        _session.Action = actionId;
        _session.Partner = initiator;
        _session.Subject = subject;
    }

    private bool StartIncoming()
    {
        if (!_session.Incoming)
            return false;

        InitializeConversationContact(_session.Partner, _details.PlayerSeat);
        _session.BeginIncoming(RoomId);
        CampusConversationLine[] question = _dialogue.Opening(_session.Action, _session.Partner, _details.PlayerSeat, _session.Subject);
        DisplayParticipant(_preview, _session.Partner, NoInterruptionClip);
        BeginLines(Phase.IncomingQuestion, question);

        return true;
    }

    private void AdvanceIncoming()
    {
        if (_phase == Phase.IncomingQuestion && _session.TryBeginGust(!LineVoiceActive))
        {
            StartGust();

            return;
        }

        _session.CancelPendingGust();

        if (_phase == Phase.IncomingReply)
        {
            _session.FinishIncomingTalk();
            _session.CompleteManualTerminal(HomeContinuation, RoomId);
            Closed?.Invoke();

            return;
        }

        if (_session.Action == (int)CampusAction.NeverMind || CampusSocialState.IsForcedConversation(_session.Action))
        {
            _session.CompleteManualTerminal(HomeContinuation, RoomId);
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
                _session.PendingIncomingAnswer ??= (int)response;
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
        _session.ResolveIncoming(ActionContext(), (CampusResponse)response, outcome => ActionResolved?.Invoke(outcome));

        if (_session.Action == (int)CampusAction.Fight && _session.Outcome?.Response == (int)CampusResponse.Accepted)
        {
            // 0x458d70 switches to the fight controller on acceptance.
            Closed?.Invoke();

            return;
        }

        CampusConversationLine[] replyLines = _dialogue.IncomingReply(_session.Action, _session.Partner, _session.Subject, response, _session.Outcome);
        BeginLines(Phase.IncomingReply, replyLines);
    }
}