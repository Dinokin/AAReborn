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
    private const int LastManualEncounterRoom = 52;

    internal CampusSocialOutcome? ResolveManualNeverMindConversation(int initiator, int recipient, Func<int> draw, int conversationRoom)
    {
        if (GetRules() is null)
            return null;

        var outcome = new CampusSocialOutcome(NeverMindAction, initiator, recipient, NeverMindControllerResponse, NeverMindControllerScore, NeverMindRelationshipRow);
        ApplyManualTerminalEffects(outcome, NeverMindMoodRow, draw);

        if (conversationRoom is >= (int)CampusRoom.MaleHome and <= LastManualEncounterRoom)
        {
            int partner = initiator == _playerSeat ? recipient : initiator;
            ConsumeEarnedManualEncounterAgreements(partner);
            _pendingEncounters.Add(outcome);
        }

        return outcome;
    }

    internal bool CanResolvePublicNeverMindConversation(int initiator, int recipient)
    {
        if (initiator == recipient || !_actors.ContainsKey(initiator) || !_actors.ContainsKey(recipient))
            return false;

        bool includesPlayer = initiator == _playerSeat || recipient == _playerSeat;
        bool autoPlayer = GameSession.EffectiveAutoPlayer;

        if (includesPlayer && !autoPlayer)
            return false;

        // Matching Ignore history owns 43C610's alternate 888 continuation.
        if (HasAcceptedIgnoreRequest(recipient, initiator))
            return false;

        return GetRules() is not null;
    }

    // Only the owned normal public controller may enter here. Native alternate
    // controller 1A and activity flag 32 have distinct continuations; their scene
    // producers are not represented or inferred by this response 0 resolver.
    internal bool ResolvePublicNeverMindConversation(int initiator, int recipient, Func<int> draw, Action<CampusSocialOutcome> startController)
    {
        if (!CanResolvePublicNeverMindConversation(initiator, recipient))
            return false;

        Actor sender = _actors[initiator];
        Actor receiver = _actors[recipient];
        CampusSocialRelation towardRecipient = _relationships[(initiator, recipient)];
        CampusSocialRelation towardSender = _relationships[(recipient, initiator)];
        CampusSocialRules rules = _rules!;
        RecordPublicPairContact(sender, receiver);

        // 587C00's action 52 branch returns before score, response and Ignore lotteries.
        // 587C9F/587CB9 update recipient then initiator.
        rules.ApplyRelationship(NeverMindRelationshipRow, RecipientRelationshipBlock, receiver, sender, towardSender, draw);
        rules.ApplyRelationship(NeverMindRelationshipRow, InitiatorRelationshipBlock, sender, receiver, towardRecipient, draw);
        rules.ApplyMood(NeverMindMoodRow, RecipientMoodBlock, receiver, draw, sender);
        rules.ApplyMood(NeverMindMoodRow, InitiatorMoodBlock, sender, draw, receiver);

        var outcome = new CampusSocialOutcome(NeverMindAction, initiator, recipient, NeverMindControllerResponse, NeverMindControllerScore, NeverMindRelationshipRow);

        // 43E600 starts the original voice before 43DC30's second contact and
        // 5193F0/519390's counters for action 52 with response 0.
        startController(outcome);
        RecordPublicPairContact(_actors[initiator], _actors[recipient]);
        RecordPairAction(sender, receiver, NeverMindAction, NeverMindControllerResponse);
        sender.RefreshContactHistory(recipient);
        receiver.RefreshContactHistory(initiator);
        receiver.RefreshGrievance(initiator);

        return true;
    }
}