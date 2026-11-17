internal sealed partial class CampusSocialState
{
    private const int InternalConversation52Action = (int)CampusAction.NeverMind;
    private const int InternalConversation52Response = (int)CampusResponse.Refused;
    private const int InternalConversation52Score = 0;
    private const int InternalConversation52RelationshipRow = 137;
    private const int InternalConversation52MoodRow = 142;
    private const int InternalConversation52SenderRelationshipColumn = 0;
    private const int InternalConversation52RecipientRelationshipColumn = 4;
    private const int InternalConversation52SenderMoodColumn = 0;
    private const int InternalConversation52RecipientMoodColumn = 9;
    private const int LastManualEncounterRoom = 52;

    internal CampusSocialOutcome? ResolveManualConversation52(
        int initiator,
        int recipient,
        Func<int> draw,
        int? room = null)
    {
        if (GetRules() is not { } rules)
        {
            return null;
        }

        var outcome = new CampusSocialOutcome(
            InternalConversation52Action,
            initiator,
            recipient,
            InternalConversation52Response,
            InternalConversation52Score,
            InternalConversation52RelationshipRow);
        ApplyManualTerminalEffects(outcome, InternalConversation52MoodRow, draw);
        if (room is >= (int)CampusRoom.MaleHome and <= LastManualEncounterRoom)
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
        var other = _actors[partner];
        bool playerInitiates = outcome.InitiatorSeat == _playerSeat;
        int playerRelationshipColumn = playerInitiates ? InternalConversation52SenderRelationshipColumn : InternalConversation52RecipientRelationshipColumn;
        int otherRelationshipColumn = playerInitiates ? InternalConversation52RecipientRelationshipColumn : InternalConversation52SenderRelationshipColumn;
        int playerMoodColumn = playerInitiates ? InternalConversation52SenderMoodColumn : InternalConversation52RecipientMoodColumn;
        int otherMoodColumn = playerInitiates ? InternalConversation52RecipientMoodColumn : InternalConversation52SenderMoodColumn;
        rules.ApplyRelationship(
            outcome.EffectRow,
            playerRelationshipColumn,
            player,
            other,
            _relationships[(_playerSeat, partner)],
            draw);
        rules.ApplyRelationship(
            outcome.EffectRow,
            otherRelationshipColumn,
            other,
            player,
            _relationships[(partner, _playerSeat)],
            draw);
        if (repeatedRefusal)
        {
            _actors[outcome.RecipientSeat].RecordEvent(AutomaticRepeatedHistoryType, 0, outcome.InitiatorSeat);
        }
        rules.ApplyMood(
            moodRow,
            playerMoodColumn,
            player,
            draw,
            other);
        if (repeatedRefusal)
        {
            _actors[outcome.RecipientSeat].RecordEvent(AutomaticRepeatedHistoryType, 0, outcome.InitiatorSeat);
        }
        rules.ApplyMood(
            moodRow,
            otherMoodColumn,
            other,
            draw,
            player);

    }

    internal bool CanResolveNormalPublicConversation52(int initiator, int recipient)
    {
        if (initiator == recipient || !_actors.ContainsKey(initiator) || !_actors.ContainsKey(recipient))
        {
            return false;
        }

        bool includesPlayer = initiator == _playerSeat || recipient == _playerSeat;
        bool autoPlayer = CampusSocialRules.AdditionalFlag("pc_auto_mode");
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
    internal CampusSocialOutcome? ResolveNormalPublicConversation52(
        int initiator,
        int recipient,
        Func<int> draw,
        Action<CampusSocialOutcome> startController)
    {
        if (!CanResolveNormalPublicConversation52(initiator, recipient))
        {
            return null;
        }

        var sender = _actors[initiator];
        var receiver = _actors[recipient];
        var towardRecipient = _relationships[(initiator, recipient)];
        var towardSender = _relationships[(recipient, initiator)];
        var rules = _rules!;
        RecordPublicPairContact(initiator, recipient);

        // 587C00's action 52 branch returns before score, response and Ignore lotteries.
        // 587C9F/587CB9 update recipient then initiator.
        rules.ApplyRelationship(
            InternalConversation52RelationshipRow,
            InternalConversation52RecipientRelationshipColumn,
            receiver,
            sender,
            towardSender,
            draw);
        rules.ApplyRelationship(
            InternalConversation52RelationshipRow,
            InternalConversation52SenderRelationshipColumn,
            sender,
            receiver,
            towardRecipient,
            draw);
        rules.ApplyMood(
            InternalConversation52MoodRow,
            InternalConversation52RecipientMoodColumn,
            receiver,
            draw,
            sender);
        rules.ApplyMood(
            InternalConversation52MoodRow,
            InternalConversation52SenderMoodColumn,
            sender,
            draw,
            receiver);

        var outcome = new CampusSocialOutcome(
            InternalConversation52Action,
            initiator,
            recipient,
            InternalConversation52Response,
            InternalConversation52Score,
            InternalConversation52RelationshipRow);

        // 43E600 starts the original voice before 43DC30's second contact and
        // 5193F0/519390's counters for action 52 with response 0.
        startController(outcome);
        RecordPublicPairContact(initiator, recipient);
        sender.Status.RecordAction(
            recipient,
            InternalConversation52Action,
            InternalConversation52Response,
            sent: true);
        receiver.Status.RecordAction(
            initiator,
            InternalConversation52Action,
            InternalConversation52Response,
            sent: false);
        var key = (initiator, recipient, InternalConversation52Action);
        _recent[key] = _recent.GetValueOrDefault(key).Add(InternalConversation52Response);
        _daily[key] = _daily.GetValueOrDefault(key).Add(InternalConversation52Response);
        sender.RefreshContactHistory(recipient);
        receiver.RefreshContactHistory(initiator);
        receiver.RefreshGrievance(initiator);

        return outcome;
    }
}
