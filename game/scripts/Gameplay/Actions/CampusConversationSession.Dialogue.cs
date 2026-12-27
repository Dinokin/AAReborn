using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Actions;

internal enum CampusDialoguePhase
{
    Greeting = 0,
    Choices = 1,
    Reply = 2,
    IncomingQuestion = 3,
    IncomingChoice = 4,
    IncomingReply = 5,
    DateGreeting = 6,
    InterruptionChoice = 8,
    InterruptionReply = 9,
    ManualInterventionReply = 10,
    EncounterInterruptionChoice = 11,
    EncounterInterruptionReply = 12,
    PublicReactionReply = 13,
    GustOpening = 14,
    GustQuestion = 15,
    GustChoice = 16,
    GustReply = 17
}

internal sealed partial class CampusConversationSession
{
    private bool _openingReply;


    internal bool CompletedDate { get; private set; }
    internal bool DepartingDate { get; private set; }
    internal bool GreetingEndsConversation { get; private set; }

    private void InitializeConversationContact(int initiator, int recipient, int room)
    {
        social.CompletePublicMeetingContact(initiator, recipient, room, CampusRandom.Draw);
        social.RecordConversationContact(initiator, recipient);
    }

    internal CampusGreetingSelection BeginGreeting(bool introduction, CampusPeriod period, int room, CampusGreetingContext? context)
    {
        CampusGreetingSelection selection;

        if (introduction)
        {
            selection = new CampusGreetingSelection(CampusGreetingRow.Newcomer);
        }
        else
        {
            InitializeConversationContact(details.PlayerSeat, Partner, room);
            selection = social.SelectGreeting(Partner, details.PlayerSeat, details, period, context ?? new CampusGreetingContext(room, [], []));
        }

        GreetingEndsConversation = selection.EndsConversation;

        return selection;
    }

    internal CampusConversationLine[] BeginHomeContinuation(CampusSocialOutcome outcome, CampusConversationLines lines)
    {
        _openingReply = true;
        Outcome = outcome;
        Action = outcome.Action;
        Incoming = outcome.InitiatorSeat != details.PlayerSeat;
        social.RecordConversationContact(outcome.InitiatorSeat, outcome.RecipientSeat);

        return lines.HomeContinuation(outcome);
    }

    internal CampusConversationLine[] BeginDoorReply(CampusSocialOutcome outcome, CampusConversationLines lines)
    {
        Outcome = outcome;
        Action = outcome.Action;

        return lines.SpecialDoorReply(Partner, (CampusResponse)outcome.Response);
    }

    internal CampusConversationLine[] BeginEncounterEnding(int result, CampusConversationLines lines)
    {
        _openingReply = true;
        Action = (int)CampusAction.EncounterEnding;

        return lines.EncounterEnding(Partner, result);
    }

    internal CampusConversationLine[] BeginFightReply(CampusSocialOutcome outcome, bool partnerWon, CampusConversationLines lines)
    {
        Action = outcome.Action;

        return lines.FightResult(Partner, partnerWon);
    }

    internal CampusConversationLine[] BeginDate(int? initiator, int? outcomeTier, int room, CampusConversationLines lines)
    {
        _openingReply = true;
        Action = (int)CampusAction.PromisedDate;

        if (outcomeTier is { } tier)
        {
            CompletedDate = true;

            return lines.DateResult(Partner, tier);
        }

        bool partnerInitiated = initiator == Partner;
        InitializeConversationContact(initiator!.Value, partnerInitiated ? details.PlayerSeat : Partner, room);

        return lines.DateGreeting(Partner, partnerInitiated);
    }

    internal bool TryDepartDate()
    {
        if (DepartingDate)
            return false;

        DepartingDate = true;

        return true;
    }

    internal void ConfigureGameEnding(int action)
    {
        _openingReply = true;
        Action = action;
    }

    internal void ObserveTeacherDismissalLine(int index)
    {
        ObserveTalk(AauPlayerTalkState.DismissalOrContestEnd, index + 1);
    }

    internal void ObserveLine(CampusDialoguePhase phase, int index, int lineCount)
    {
        AauPlayerTalkState state = phase switch
        {
            CampusDialoguePhase.EncounterInterruptionReply or CampusDialoguePhase.InterruptionReply => InterruptionTalkState,
            CampusDialoguePhase.Reply when _openingReply => AauPlayerTalkState.Opening,
            CampusDialoguePhase.DateGreeting or CampusDialoguePhase.Greeting or CampusDialoguePhase.IncomingQuestion or CampusDialoguePhase.GustOpening or CampusDialoguePhase.PublicReactionReply => AauPlayerTalkState.Opening,
            CampusDialoguePhase.GustQuestion => AauPlayerTalkState.Choosing,
            CampusDialoguePhase.IncomingReply => AauPlayerTalkState.Reply,
            CampusDialoguePhase.GustReply or CampusDialoguePhase.Reply => AauPlayerTalkState.Finished,
            CampusDialoguePhase.ManualInterventionReply => (AauPlayerTalkState)_manualInterventionPhase,
            _ => throw new InvalidOperationException("Choice controls have no dialogue line.")
        };

        if (index == 0)
            ObserveTalk(state, 0);

        // The gust's first sound never advances the dialogue-record cursor.
        if (index < lineCount && phase != CampusDialoguePhase.GustOpening)
            ObserveTalk(state, index + 1);
    }
}