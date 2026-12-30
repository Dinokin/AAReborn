using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Actions.Conversations;

internal enum CampusInterruptionCueKind
{
    Speech,
    Challenge,
    Reaction,
    FightChoice,
    PartnerChoice,
    Wait,
    ThreeCharacterEncounter,
    FinishManualContest,
    Complete
}

internal readonly record struct CampusInterruptionCue(CampusInterruptionCueKind Kind, int Speaker = -1, int Row = -1, int? Winner = null);

internal sealed partial class CampusConversationSession
{
    private const double InterruptionChoiceTimeoutSeconds = 10;
    private CampusEncounterDecision _decision = new(EncounterPartnerSelection.Unmade);
    private double _interruptionElapsed;
    private CampusResponse _interruptionResponse = CampusResponse.Accepted;
    private EncounterContestStep _interruptionStep;
    private bool? _pendingContest;
    private bool _pendingJoinEncounter;
    internal int? InterruptedPartner { get; private set; }
    internal int? ResolvedInterruptionPartner { get; private set; }
    internal CampusEncounterRequest? InterruptedEncounter { get; private set; }
    internal CampusManualIntervention? ManualIntervention { get; private set; }

    internal CampusEncounterInterruption? EncounterInterruption { get; private set; }

    private AauPlayerTalkState InterruptionTalkState { get; set; }

    internal bool InterruptionComplete { get; private set; }
    internal bool WaitingForDecision { get; private set; }
    internal double DecisionDelay { get; private set; }

    internal void ConfigureObservedInterruption(int secondParticipant, CampusEncounterRequest? encounter)
    {
        InterruptedPartner = secondParticipant;
        InterruptedEncounter = encounter;

        if (encounter is not null)
            Action = (int)CampusAction.EndInterruptedEncounter;
    }

    internal bool CanJoinInterruptedEncounter() => InterruptedEncounter is not null && social.CanJoinEncounterGroup(details.PlayerSeat, Partner, InterruptedPartner!.Value);

    internal void BeginObservedInterruption()
    {
        if (InterruptedEncounter is null)
            Action = (int)CampusAction.EndInterruptedConversation;

        ObserveTalk(AauPlayerTalkState.Opening, 0);
    }

    internal IEnumerable<CampusInterruptionReply> ResolveConversationInterruption(CampusAction response)
    {
        InterruptionTalkState = AauPlayerTalkState.Opening;
        int secondParticipant = InterruptedPartner!.Value;
        ResolvedInterruptionPartner = secondParticipant;
        Action = (int)response;

        if (response == CampusAction.ContestConversation)
            return CampusConversationLines.InterruptionContest(social, details.PlayerSeat, Partner, secondParticipant);

        CampusInterruptionResponses responses = social.InterruptionResponses(details.PlayerSeat, Partner, secondParticipant);

        return
        [
            new CampusInterruptionReply(Partner, CampusConversationLines.ConversationInterventionResponseRow + responses.Selected),
            new CampusInterruptionReply(secondParticipant, CampusConversationLines.ConversationInterventionResponseRow + responses.Partner)
        ];
    }

    internal CampusEncounterInterruption PreparePlayerEncounterInterruption(int action)
    {
        ResolvedInterruptionPartner = InterruptedPartner;

        return new CampusEncounterInterruption(details.PlayerSeat, action, Partner, InterruptedPartner!.Value);
    }

    internal void ConfigureManualIntervention(CampusManualIntervention task)
    {
        ManualIntervention = task;
        Action = task.ActionId;

        if (task.ActionId != (int)CampusAction.ContestConversation)
            return;

        // The original conversation partner stays in the first visible slot.
        Partner = task.Selected == details.PlayerSeat ? task.OtherSeat : task.Selected;
        InterruptedPartner = task.Observer;

        EncounterInterruption = new CampusEncounterInterruption(task.Observer, task.ActionId, task.Selected, task.OtherSeat);
    }

    internal void ConfigureEncounterInterruption(CampusEncounterInterruption interruption, CampusEncounterRequest encounter)
    {
        EncounterInterruption = interruption;
        InterruptedEncounter = encounter;
        Action = interruption.ActionId;

        if (Action == (int)CampusAction.ContestEncounter)
            _encounterContestNpcResponse = CampusResponse.Refused;

        int[] classmates = new[]
        {
            interruption.ObserverSeat,
            interruption.TargetSeat,
            interruption.OtherSeat
        }.Where(seat => seat != details.PlayerSeat).ToArray();

        Partner = classmates[0];
        InterruptedPartner = classmates[1];
    }

    private int BeginThreeCharacterEncounter(CampusEncounterInterruption task, Action<CampusThreeCharacterEncounter>? begin)
    {
        int additional = task.ObserverSeat == details.PlayerSeat ? task.OtherSeat : task.ObserverSeat;
        var encounter = new CampusThreeCharacterEncounter(details.PlayerSeat, task.TargetSeat, additional);
        begin?.Invoke(encounter);
        social.CompleteThreeCharacterEncounter(encounter);
        Action = (int)CampusAction.ThreeCharacterEncounter;

        return additional;
    }

    private CampusEncounterInterruptionResult ResolveEncounterInterruption(CampusEncounterInterruption task, int response, CampusEncounterDecision decision)
    {
        // 44DC90 starts another high-detail scene only when the winning pair includes the player.
        bool restart = task.ActionId == (int)CampusAction.ContestEncounter && decision.Winner is { } winner && (winner == details.PlayerSeat || task.OtherSeat == details.PlayerSeat);

        return new CampusEncounterInterruptionResult(task, response, (int)decision.Choice, decision.Winner, restart);
    }

    internal void QueueInterruption(bool contest)
    {
        _pendingContest ??= contest;
    }

    internal void QueueJoinEncounter()
    {
        _pendingJoinEncounter = true;
    }

    internal CampusAction? TickInterruption(double delta)
    {
        _interruptionElapsed += delta;
        bool timedOut = _interruptionElapsed >= InterruptionChoiceTimeoutSeconds;

        if (!timedOut && _pendingJoinEncounter)
            return CampusAction.JoinThreeCharacterEncounter;

        if (!timedOut && !_pendingContest.HasValue)
            return null;

        bool contest = !timedOut && _pendingContest == true;

        if (InterruptedEncounter is not null)
            return contest ? CampusAction.ContestEncounter : CampusAction.EncounterObserved;

        return contest ? CampusAction.ContestConversation : CampusAction.ConversationIntervention;
    }

    internal void AdvanceInterruptionTalk()
    {
        InterruptionTalkState++;

        // For a player-initiated contest the observer result has no NPC speaker.
        if (Action == (int)CampusAction.ContestConversation && InterruptionTalkState == AauPlayerTalkState.ObserverResult)
            InterruptionTalkState = AauPlayerTalkState.TargetResult;
    }

    internal void StartInterruptionDialogue()
    {
        // 44FB60 seeds this once per conversation for the NPC decision at 44D210.
        if (Action == (int)CampusAction.ContestConversation)
            DecisionDelay = (ManualContestDecisionMinimumMilliseconds + CampusRandom.Draw() % ManualContestDecisionDelayChoices) / ManualContestMillisecondsPerSecond;
    }

    internal CampusInterruptionCue AdvanceInterruption(CampusConversationLines lines, Action<CampusThreeCharacterEncounter>? begin)
    {
        CampusEncounterInterruption task = EncounterInterruption!;
        EncounterContestStep step = _interruptionStep++;
        InterruptionTalkState = (AauPlayerTalkState)step;

        // The native state hook precedes the contest tick, including phases without a spoken line.
        if (task.ActionId == (int)CampusAction.ContestEncounter)
            ObserveTalk(InterruptionTalkState, 0);

        return (CampusAction)task.ActionId switch
        {
            CampusAction.ContestConversation => AdvanceManualContest(step),
            CampusAction.JoinThreeCharacterEncounter => AdvanceThreeCharacterEncounter((ThreeCharacterEncounterStep)step, task, begin),
            CampusAction.EncounterObserved => AdvanceStop(step, task, lines),
            _ => AdvanceContest(step, task, lines)
        };
    }

    private CampusInterruptionCue AdvanceStop(EncounterContestStep step, CampusEncounterInterruption task, CampusConversationLines lines)
    {
        switch (step)
        {
            case EncounterContestStep.Opening:
                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, task.ObserverSeat, CampusConversationLines.EncounterStopOpeningRow);
            case EncounterContestStep.TargetReply:
            case EncounterContestStep.Challenge:
                int speaker = step == EncounterContestStep.TargetReply ? task.TargetSeat : task.OtherSeat;

                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, speaker, lines.StopReplyRow(speaker, task.ObserverSeat, InterruptedEncounter));
            default:
                return FinishInterruption();
        }
    }

    private CampusInterruptionCue AdvanceContest(EncounterContestStep step, CampusEncounterInterruption task, CampusConversationLines lines)
    {
        switch (step)
        {
            case EncounterContestStep.Opening:
                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, task.ObserverSeat, CampusConversationLines.EncounterContestOpeningRow);
            case EncounterContestStep.TargetReply:
                if (task.TargetSeat == details.PlayerSeat)
                    return new CampusInterruptionCue(CampusInterruptionCueKind.FightChoice);

                _encounterContestNpcResponse = CampusResponse.Accepted;

                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, task.TargetSeat, lines.TargetReplyRow(task.TargetSeat, InterruptedEncounter));
            case EncounterContestStep.Challenge:
                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, task.ObserverSeat, CampusConversationLines.EncounterContestChallengeRow);
            case EncounterContestStep.PartnerChoice:
                if (task.OtherSeat == details.PlayerSeat)
                    return new CampusInterruptionCue(CampusInterruptionCueKind.PartnerChoice);

                _decision = ResolveNpcEncounterDecision(task);

                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, task.OtherSeat, CampusConversationLines.PartnerChoiceRow(_decision.Choice), _decision.Winner);
            case EncounterContestStep.ObserverResult:
            case EncounterContestStep.TargetResult:
                int speaker = step == EncounterContestStep.ObserverResult ? task.ObserverSeat : task.TargetSeat;

                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, speaker, lines.ReactionRow(speaker, _decision, InterruptedEncounter));
            case EncounterContestStep.Complete:
            default:
                return FinishInterruption();
        }
    }

    internal void AnswerContest(bool fight, int answer)
    {
        if (fight)
        {
            if (EncounterInterruption!.ActionId == (int)CampusAction.ContestConversation)
            {
                if (SetManualContestChallengeAnswer((EncounterFightChoice)answer))
                    _interruptionStep = EncounterContestStep.Complete;
            }
            else
            {
                _interruptionResponse = ChooseEncounterFight((EncounterFightChoice)answer);

                if (answer != (int)EncounterFightChoice.Fight)
                    _interruptionStep = EncounterContestStep.Complete;
            }
        }
        else if (EncounterInterruption!.ActionId == (int)CampusAction.ContestConversation)
        {
            _decision = new CampusEncounterDecision((EncounterPartnerSelection)answer, DecideManualContest((EncounterPartnerSelection)answer));
        }
        else
        {
            _decision = SelectEncounterPartner(EncounterInterruption, answer);
        }
    }

    private CampusInterruptionCue AdvanceManualContest(EncounterContestStep step)
    {
        CampusManualIntervention task = ManualIntervention!;

        switch (step)
        {
            case EncounterContestStep.Opening:
                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, task.Observer, CampusConversationLines.ManualContestOpeningRow);
            case EncounterContestStep.TargetReply:
                if (task.Selected == details.PlayerSeat)
                    return new CampusInterruptionCue(CampusInterruptionCueKind.FightChoice);

                CampusResponse response = ResolveManualContestChallenge();

                if (response == CampusResponse.Refused)
                    _interruptionStep = EncounterContestStep.Complete;

                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, task.Selected, CampusConversationLines.ChallengeReplyRow(response));
            case EncounterContestStep.Challenge:
                int challenger = task.Selected == details.PlayerSeat ? task.Observer : task.Selected;

                return new CampusInterruptionCue(CampusInterruptionCueKind.Challenge, challenger, CampusConversationLines.ManualContestChallengeRow);
            case EncounterContestStep.PartnerChoice:
                if (task.OtherSeat == details.PlayerSeat)
                    return new CampusInterruptionCue(CampusInterruptionCueKind.PartnerChoice);

                if (!WaitingForDecision)
                {
                    WaitingForDecision = true;
                    _interruptionStep = EncounterContestStep.PartnerChoice;

                    return new CampusInterruptionCue(CampusInterruptionCueKind.Wait);
                }

                WaitingForDecision = false;
                _decision = new CampusEncounterDecision(EncounterPartnerSelection.Unmade, DecideManualContest(null));

                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, task.OtherSeat, CampusConversationLines.ContestDecisionRow(ManualContestResult), _decision.Winner);
            case EncounterContestStep.ObserverResult:
            case EncounterContestStep.TargetResult:
                int speaker = step == EncounterContestStep.ObserverResult ? task.Observer : task.Selected;

                return new CampusInterruptionCue(CampusInterruptionCueKind.Reaction, speaker, CampusInterruptionReply.ContestReactionRow(ManualContestResult, speaker, _decision.Winner), _decision.Winner);
            case EncounterContestStep.Complete:
                InterruptionComplete = true;

                return new CampusInterruptionCue(CampusInterruptionCueKind.FinishManualContest);
            default:
                throw new ArgumentOutOfRangeException(nameof(step));
        }
    }

    private CampusInterruptionCue AdvanceThreeCharacterEncounter(ThreeCharacterEncounterStep step, CampusEncounterInterruption task, Action<CampusThreeCharacterEncounter>? begin)
    {
        bool playerJoins = task.ObserverSeat == details.PlayerSeat;

        switch (step)
        {
            case ThreeCharacterEncounterStep.Opening:
                // 460CF0 skips the player's opener.
                InterruptionTalkState = playerJoins ? AauPlayerTalkState.Choosing : AauPlayerTalkState.Opening;

                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, playerJoins ? task.TargetSeat : task.ObserverSeat, playerJoins ? CampusConversationLines.PlayerJoinReplyRow : CampusConversationLines.NpcJoinOpeningRow);
            case ThreeCharacterEncounterStep.Reply:
                InterruptionTalkState = playerJoins ? AauPlayerTalkState.Reply : AauPlayerTalkState.Choosing;

                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, playerJoins ? task.OtherSeat : task.TargetSeat, playerJoins ? CampusConversationLines.PlayerJoinOtherRow : CampusConversationLines.NpcJoinReplyRow);
            case ThreeCharacterEncounterStep.Begin:
                InterruptionTalkState = AauPlayerTalkState.Opening;

                return new CampusInterruptionCue(CampusInterruptionCueKind.ThreeCharacterEncounter, BeginThreeCharacterEncounter(task, begin), CampusConversationLines.AdditionalOutroRow);
            case ThreeCharacterEncounterStep.Outro:
                InterruptionTalkState = AauPlayerTalkState.Choosing;

                return new CampusInterruptionCue(CampusInterruptionCueKind.Speech, task.TargetSeat, CampusConversationLines.PartnerOutroRow);
            default:
                return FinishInterruption();
        }
    }

    private CampusInterruptionCue FinishInterruption()
    {
        InterruptionComplete = true;

        return new CampusInterruptionCue(CampusInterruptionCueKind.Complete);
    }

    internal CampusEncounterInterruptionResult InterruptionResult() => ResolveEncounterInterruption(EncounterInterruption!, (int)_interruptionResponse, _decision);

    private enum ThreeCharacterEncounterStep
    {
        Opening = 0,
        Reply = 1,
        Begin = 2,
        Outro = 3
    }

    private enum EncounterContestStep
    {
        Opening = 0,
        TargetReply = 1,
        Challenge = 2,
        PartnerChoice = 3,
        ObserverResult = 4,
        TargetResult = 5,
        Complete = 6
    }
}