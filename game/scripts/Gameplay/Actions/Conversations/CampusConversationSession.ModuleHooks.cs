using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Actions.Conversations;

internal sealed partial class CampusConversationSession
{
    private const int ExploitableTraitIndex = 35;
    private int _playerAnswer = -1;
    private int _selectedAction = (int)CampusAction.None;
    private int _talkLine;
    private bool _talkStarted;
    private AauPlayerTalkState _talkState;

    internal int? ModuleRouteFlags { get; set; }

    private AauConversationActors? ModuleActors { get; set; }

    internal AauConversationActors SetModuleActor(bool first, AauModuleSession.ModuleActorIdentity? actor)
    {
        ModuleActors = first ? new AauConversationActors(actor, ModuleActors?.Second) : new AauConversationActors(ModuleActors?.First, actor);

        return ModuleActors;
    }

    internal void BeginTalk()
    {
        _talkStarted = true;
        social.Modules?.BeginPlayerTalk(this);
    }

    private void ObserveTalk(AauPlayerTalkState state, int line)
    {
        if (social.Modules is not { } modules)
            return;

        _talkStarted = true;
        _talkState = state;
        _talkLine = line;
        modules.ObservePlayerTalk(this, details.PlayerSeat, TalkFrame());
    }

    internal void WaitForTalkChoice()
    {
        ObserveTalk(AauPlayerTalkState.Choosing, _talkLine);
    }

    private void FinishIncomingTalk()
    {
        ObserveTalk(AauPlayerTalkState.Finished, _talkLine);
    }

    internal void SelectTalkAction(int action, int? subject, int? meetingRoom)
    {
        Action = action;
        MeetingRoom = meetingRoom;
        Subject = subject;
        ModuleRouteFlags = null;
        _selectedAction = Action;
        ObserveTalk(AauPlayerTalkState.Reply, _talkLine);
    }

    internal void EndTalk(bool deferFightConversationEnd = false)
    {
        if (!_talkStarted || social.Modules is not { } modules)
            return;

        _talkStarted = false;
        modules.EndPlayerTalk(this, details.PlayerSeat);

        if (deferFightConversationEnd)
            return;

        int action = Outcome?.Action ?? TalkFrame().Action;

        if (ManualIntervention is { } intervention)
        {
            modules.EndConversationPair(intervention.Observer, intervention.Selected, action);
            modules.EndConversation(intervention.OtherSeat, -1, action);
        }
        else
        {
            modules.EndConversationPair(Incoming ? Partner : details.PlayerSeat, Incoming ? details.PlayerSeat : Partner, action, this);

            if (InterruptedPartner is { } third && third != Partner && third != details.PlayerSeat)
                modules.EndConversation(third, -1, action);
        }

        if (Outcome is { Response: (int)CampusResponse.Accepted } accepted && ModuleRouteFlags is { } flags)
            accepted.ModuleRoute = social.BindModuleEncounterRoute(accepted.InitiatorSeat, accepted.RecipientSeat, flags);
    }

    private AauPlayerTalkContext TalkFrame()
    {
        int currentAction = Incoming || Action != (int)CampusAction.Encourage || _selectedAction != (int)CampusAction.None || Outcome is not null ? Action : (int)CampusAction.None;

        return new AauPlayerTalkContext(_talkState, _talkLine, currentAction)
        {
            Conversation = this,
            Actors = ModuleActors,
            AnswerAction = _selectedAction,
            NpcResponse = _encounterContestNpcResponse is { } contestResponse ? (int)contestResponse : (int)NativeAnswer(Incoming ? null : (CampusResponse?)Outcome?.Response),
            PlayerResponse = (uint)_playerAnswer < 10 ? _playerAnswer : -1,
            Answering = !Incoming && Outcome is not null
        };
    }

    internal CampusResponse ChooseIncomingReply(CampusResponse response, Func<bool> readEncounterAiEnabled)
    {
        var choice = (int)NativeAnswer(response);
        AauModuleSession? modules = social.Modules;
        AauPlayerResponseContext? reply = null;

        if (modules is not null && (modules.HasListeners(AauEventId.PlayerResponse) || modules.HasListeners(AauEventId.PlayerAfterResponse)))
        {
            _playerAnswer = choice;
            reply = new AauPlayerResponseContext(TalkFrame(), choice);
            modules.Dispatch(new AauTriggerEvent(AauEventId.PlayerResponse, details.PlayerSeat, reply));
            choice = reply.Normal;
        }

        if (Action == (int)CampusAction.ForceEncounter && readEncounterAiEnabled() && social.HasTrait(details.PlayerSeat, ExploitableTraitIndex))
            choice = (int)NativeConversationAnswer.Yes;

        if (reply is not null)
        {
            if (reply.Strong != -1)
                choice = reply.Strong;

            if (reply.Absolute != -1)
                choice = reply.Absolute;

            reply.Effective = (uint)choice < 10 ? choice : -1;
            modules!.Dispatch(new AauTriggerEvent(AauEventId.PlayerAfterResponse, details.PlayerSeat, reply));
        }

        _playerAnswer = choice;

        // 458D70 maps every other raw choice to Pardon, including module-written values.
        return (NativeConversationAnswer)choice switch
        {
            NativeConversationAnswer.Yes => CampusResponse.Accepted,
            NativeConversationAnswer.No => CampusResponse.Refused,
            _ => CampusResponse.Pardon
        };
    }

    private static NativeConversationAnswer NativeAnswer(CampusResponse? response)
    {
        return response switch
        {
            CampusResponse.Accepted => NativeConversationAnswer.Yes,
            CampusResponse.Refused => NativeConversationAnswer.No,
            CampusResponse.Pardon => NativeConversationAnswer.Pardon,
            _ => NativeConversationAnswer.Unanswered
        };
    }

    private enum NativeConversationAnswer
    {
        Unanswered = -1,
        Yes = 0,
        No = 1,
        Pardon = 2
    }
}