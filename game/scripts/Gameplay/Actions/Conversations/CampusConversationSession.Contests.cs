using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions.Conversations;

internal enum EncounterPartnerSelection
{
    Unmade = -1,
    ApproachedParticipant = 0,
    Observer = 1,
    Neither = 2,
    Pardon = 3
}

internal enum EncounterFightChoice
{
    Fight,
    Avoid,
    Pardon
}

internal readonly record struct CampusContestAnswer(int Choice, bool TimedOut);
internal readonly record struct CampusEncounterDecision(EncounterPartnerSelection Choice, int? Winner = null);

internal sealed partial class CampusConversationSession
{
    private const double ContestChoiceTimeout = 10;
    private const int ManualContestDecisionMinimumMilliseconds = 1000;
    private const int ManualContestDecisionDelayChoices = 1001;
    private const double ManualContestMillisecondsPerSecond = 1000;
    private double _contestChoiceElapsed;
    private int _contestDefaultChoice;
    private CampusResponse? _encounterContestNpcResponse;
    private int? _pendingContestChoice;
    private CampusConversationContestResult ManualContestResult { get; set; }

    internal void BeginContestChoice(bool fight)
    {
        ObserveTalk(InterruptionTalkState, 0);
        _contestChoiceElapsed = 0;
        _contestDefaultChoice = fight ? (int)(CanPardon ? EncounterFightChoice.Pardon : EncounterFightChoice.Avoid) : (int)(CanPardon ? EncounterPartnerSelection.Pardon : EncounterPartnerSelection.Neither);
    }

    internal bool SubmitContestChoice(int choice)
    {
        // Conversation contests wait for the timer tick. Encounter choices take effect on press.
        if (Action != (int)CampusAction.ContestConversation)
            return true;

        _pendingContestChoice ??= choice;

        return false;
    }

    internal CampusContestAnswer? TickContestChoice(double delta)
    {
        _contestChoiceElapsed += delta;
        bool timedOut = _contestChoiceElapsed >= ContestChoiceTimeout;

        if ((timedOut ? _contestDefaultChoice : _pendingContestChoice) is not { } choice)
            return null;

        _pendingContestChoice = null;

        return new CampusContestAnswer(choice, timedOut);
    }

    internal int ThirdContestChoice(bool fight) => fight ? (int)EncounterFightChoice.Pardon : (int)(CanPardon && Action != (int)CampusAction.ContestConversation ? EncounterPartnerSelection.Pardon : EncounterPartnerSelection.Neither);

    private CampusResponse ResolveManualContestChallenge()
    {
        CampusResponse response = social.ResolveManualContestChallenge(ManualIntervention!, CampusRandom.Draw);

        if (response == CampusResponse.Refused)
            ManualContestResult = CampusConversationContestResult.ChallengeAvoided;

        return response;
    }

    private bool SetManualContestChallengeAnswer(EncounterFightChoice choice)
    {
        if (choice == EncounterFightChoice.Fight)
            return false;

        ManualContestResult = choice switch
        {
            EncounterFightChoice.Avoid => CampusConversationContestResult.ChallengeAvoided,
            EncounterFightChoice.Pardon => CampusConversationContestResult.Neither,
            _ => throw new ArgumentOutOfRangeException(nameof(choice))
        };

        return true;
    }

    private int? DecideManualContest(EncounterPartnerSelection? selection)
    {
        CampusManualIntervention task = ManualIntervention!;

        ManualContestResult = selection switch
        {
            null => social.SelectManualContestResult(task, CampusRandom.Draw),
            EncounterPartnerSelection.ApproachedParticipant => CampusConversationContestResult.ApproachedParticipant,
            EncounterPartnerSelection.Observer => CampusConversationContestResult.Observer,
            EncounterPartnerSelection.Neither => CampusConversationContestResult.Neither,
            EncounterPartnerSelection.Pardon => CampusConversationContestResult.Pardon,
            _ => throw new ArgumentOutOfRangeException(nameof(selection))
        };

        int? winner = ManualContestResult switch
        {
            CampusConversationContestResult.ApproachedParticipant => task.Selected,
            CampusConversationContestResult.Observer => task.Observer,
            CampusConversationContestResult.Neither or CampusConversationContestResult.Pardon or CampusConversationContestResult.Unresolved => null,
            _ => throw new InvalidOperationException()
        };

        social.RecordManualContestDecision(task, winner);

        return winner;
    }

    internal bool CompleteManualContest() => social.CompleteManualContest(ManualIntervention!, ManualContestResult, CampusRandom.Draw);

    private CampusResponse ChooseEncounterFight(EncounterFightChoice choice)
    {
        _playerAnswer = (int)choice;

        CampusResponse response = choice switch
        {
            EncounterFightChoice.Fight => CampusResponse.Accepted,
            EncounterFightChoice.Avoid => CampusResponse.Refused,
            EncounterFightChoice.Pardon => CampusResponse.Pardon,
            _ => CampusResponse.Pardon
        };

        // 44E630 leaves the NPC response slot at zero for a player who fights.
        if (choice != EncounterFightChoice.Fight)
            _encounterContestNpcResponse = response;

        return response;
    }

    private CampusEncounterDecision SelectEncounterPartner(CampusEncounterInterruption interruption, int answer)
    {
        _playerAnswer = answer;

        if (answer >= (int)EncounterPartnerSelection.Neither)
            return new CampusEncounterDecision((EncounterPartnerSelection)answer);

        int chosen = answer == (int)EncounterPartnerSelection.ApproachedParticipant ? Partner : InterruptedPartner!.Value;
        EncounterPartnerSelection selection = chosen == interruption.TargetSeat ? EncounterPartnerSelection.ApproachedParticipant : EncounterPartnerSelection.Observer;

        return new CampusEncounterDecision(selection, chosen);
    }

    private CampusEncounterDecision ResolveNpcEncounterDecision(CampusEncounterInterruption interruption)
    {
        int resultCode = social.ContestResult(interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat);

        if (resultCode == (int)EncounterContestResult.Neither && social.HasTrait(interruption.OtherSeat, DeafInterruptionTrait))
            resultCode = (int)EncounterContestResult.Pardon;

        CampusEncounterDecision decision = (EncounterContestResult)resultCode switch
        {
            EncounterContestResult.Observer => new CampusEncounterDecision(EncounterPartnerSelection.Observer, interruption.ObserverSeat),
            EncounterContestResult.ApproachedParticipant => new CampusEncounterDecision(EncounterPartnerSelection.ApproachedParticipant, interruption.TargetSeat),
            EncounterContestResult.Neither => new CampusEncounterDecision(EncounterPartnerSelection.Neither),
            EncounterContestResult.Pardon => new CampusEncounterDecision(EncounterPartnerSelection.Pardon),
            _ => new CampusEncounterDecision((EncounterPartnerSelection)resultCode)
        };

        // 44D210 writes the NPC judge's selection into the same slot as the PC answer.
        _playerAnswer = (int)decision.Choice;

        return decision;
    }

    private enum EncounterContestResult
    {
        Observer = 0,
        ApproachedParticipant = 1,
        Neither = 2,
        Pardon = 3
    }
}