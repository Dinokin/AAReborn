using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int NeverMindAction = (int)CampusAction.NeverMind;
    private const int NeverMindControllerResponse = (int)CampusResponse.Refused;
    private const int NeverMindControllerScore = 0;
    private const int NeverMindRelationshipRow = 137;
    private const int NeverMindMoodRow = 142;
    private const int NeverMindInitiatorRelationshipOffset = 0;
    private const int NeverMindRecipientRelationshipOffset = 4;
    private const int NeverMindInitiatorMoodOffset = 0;
    private const int NeverMindRecipientMoodOffset = 9;
    private const int LastManualEncounterRoom = 52;

    internal CampusSocialOutcome? ResolveManualNeverMindConversation(
        int initiator,
        int recipient,
        Func<int> draw,
        int? conversationRoom = null)
    {
        if (GetRules() is null)
        {
            return null;
        }

        var outcome = new CampusSocialOutcome(
            NeverMindAction,
            initiator,
            recipient,
            NeverMindControllerResponse,
            NeverMindControllerScore,
            NeverMindRelationshipRow);
        ApplyManualTerminalEffects(outcome, NeverMindMoodRow, draw);
        if (conversationRoom is >= (int)CampusRoom.MaleHome and <= LastManualEncounterRoom)
        {
            int partner = initiator == _playerSeat ? recipient : initiator;
            ConsumeEarnedManualEncounterAgreements(partner);
            _pendingEncounters.Add(outcome);
        }

        return outcome;
    }

    private void ApplyManualTerminalEffects(CampusSocialOutcome outcome, int moodRow, Func<int> draw, bool repeatedRefusal = false)
    {
        var rules = _rules!;
        int partner = outcome.InitiatorSeat == _playerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        var player = _actors[_playerSeat];
        var partnerActor = _actors[partner];
        bool playerInitiates = outcome.InitiatorSeat == _playerSeat;
        int playerRelationshipColumn = playerInitiates ? NeverMindInitiatorRelationshipOffset : NeverMindRecipientRelationshipOffset;
        int otherRelationshipColumn = playerInitiates ? NeverMindRecipientRelationshipOffset : NeverMindInitiatorRelationshipOffset;
        int playerMoodColumn = playerInitiates ? NeverMindInitiatorMoodOffset : NeverMindRecipientMoodOffset;
        int otherMoodColumn = playerInitiates ? NeverMindRecipientMoodOffset : NeverMindInitiatorMoodOffset;
        rules.ApplyRelationship(
            outcome.EffectRow,
            playerRelationshipColumn,
            player,
            partnerActor,
            _relationships[(_playerSeat, partner)],
            draw);
        rules.ApplyRelationship(
            outcome.EffectRow,
            otherRelationshipColumn,
            partnerActor,
            player,
            _relationships[(partner, _playerSeat)],
            draw);
        if (repeatedRefusal)
        {
            _actors[outcome.RecipientSeat].Status.RecordEvent(AutomaticRepeatedAttemptHistoryType, 0, outcome.InitiatorSeat);
        }
        rules.ApplyMood(
            moodRow,
            playerMoodColumn,
            player,
            draw,
            partnerActor);
        if (repeatedRefusal)
        {
            _actors[outcome.RecipientSeat].Status.RecordEvent(AutomaticRepeatedAttemptHistoryType, 0, outcome.InitiatorSeat);
        }
        rules.ApplyMood(
            moodRow,
            otherMoodColumn,
            partnerActor,
            draw,
            player);

    }

    internal bool CanResolvePublicNeverMindConversation(int initiator, int recipient)
    {
        if (initiator == recipient || !_actors.ContainsKey(initiator) || !_actors.ContainsKey(recipient))
        {
            return false;
        }

        bool includesPlayer = initiator == _playerSeat || recipient == _playerSeat;
        bool autoPlayer = GameSession.EffectiveAutoPlayer;
        if (includesPlayer && !autoPlayer)
        {
            return false;
        }

        // Matching Ignore history owns 43C610's alternate 888 continuation.
        if (HasFightIgnoreHistory(recipient, initiator))
        {
            return false;
        }

        return GetRules() is not null;
    }

    // Only the owned normal public controller may enter here. Native alternate
    // controller 1A and activity flag 32 have distinct continuations; their scene
    // producers are not represented or inferred by this response 0 resolver.
    internal CampusSocialOutcome? ResolvePublicNeverMindConversation(
        int initiator,
        int recipient,
        Func<int> draw,
        Action<CampusSocialOutcome> startController)
    {
        if (!CanResolvePublicNeverMindConversation(initiator, recipient))
        {
            return null;
        }

        var sender = _actors[initiator];
        var receiver = _actors[recipient];
        var towardRecipient = _relationships[(initiator, recipient)];
        var towardSender = _relationships[(recipient, initiator)];
        var rules = _rules!;
        RecordPublicPairContact(sender, receiver);

        // 587C00's action 52 branch returns before score, response and Ignore lotteries.
        // 587C9F/587CB9 update recipient then initiator.
        rules.ApplyRelationship(
            NeverMindRelationshipRow,
            NeverMindRecipientRelationshipOffset,
            receiver,
            sender,
            towardSender,
            draw);
        rules.ApplyRelationship(
            NeverMindRelationshipRow,
            NeverMindInitiatorRelationshipOffset,
            sender,
            receiver,
            towardRecipient,
            draw);
        rules.ApplyMood(
            NeverMindMoodRow,
            NeverMindRecipientMoodOffset,
            receiver,
            draw,
            sender);
        rules.ApplyMood(
            NeverMindMoodRow,
            NeverMindInitiatorMoodOffset,
            sender,
            draw,
            receiver);

        var outcome = new CampusSocialOutcome(
            NeverMindAction,
            initiator,
            recipient,
            NeverMindControllerResponse,
            NeverMindControllerScore,
            NeverMindRelationshipRow);

        // 43E600 starts the original voice before 43DC30's second contact and
        // 5193F0/519390's counters for action 52 with response 0.
        startController(outcome);
        RecordPublicPairContact(_actors[initiator], _actors[recipient]);
        sender.Status.RecordAction(
            recipient,
            NeverMindAction,
            NeverMindControllerResponse,
            sent: true);
        receiver.Status.RecordAction(
            initiator,
            NeverMindAction,
            NeverMindControllerResponse,
            sent: false);
        var conversationHistoryKey = (initiator, recipient, NeverMindAction);
        _recent[conversationHistoryKey] = _recent.GetValueOrDefault(conversationHistoryKey).Add(NeverMindControllerResponse);
        _daily[conversationHistoryKey] = _daily.GetValueOrDefault(conversationHistoryKey).Add(NeverMindControllerResponse);
        sender.RefreshContactHistory(recipient);
        receiver.RefreshContactHistory(initiator);
        receiver.RefreshGrievance(initiator);

        return outcome;
    }
}
