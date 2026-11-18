internal readonly record struct CampusPublicFightOutcome(CampusSocialOutcome Conversation, int? Winner, int DurationMs);

internal sealed partial class CampusSocialState
{
    private const int FightMinimumDurationSeconds = 10;
    private const int FightDurationChoices = 51;
    private const int FightMillisecondsPerSecond = 1000;

    internal bool CanResolvePublicFight(int initiator, int recipient)
    {
        return CanResolveConflict((int)CampusAction.Fight, initiator, recipient) && !HasFightIgnoreHistory(recipient, initiator);
    }

    internal CampusPublicFightOutcome? ResolvePublicFight(
        int initiator,
        int recipient,
        Func<int> draw,
        int conversationRoom,
        int cycleDay,
        int roomOccupants,
        bool witnessedFight = false)
    {
        if (!CanResolvePublicFight(initiator, recipient))
        {
            return null;
        }

        Contact(); //43C610 prelude455610.
        var conversationOutcome = ResolveConflict(
            (int)CampusAction.Fight,
            initiator,
            recipient,
            draw: draw,
            conversationRoom: conversationRoom,
            cycleDay: cycleDay,
            roomOccupants: roomOccupants,
            witnessedFight: witnessedFight);
        if (conversationOutcome is null)
        {
            return null;
        }

        int? winner = null;
        int duration = 0;
        if (conversationOutcome.Response == (int)CampusResponse.Accepted)
        {
            //5881C0 draws winner (ties only), then10..60-second duration at
            //43EC90 construction, before the later43DC30 contact prelude.
            winner = CampusConflictRules.InitiatorWinsFight(
                _actors[initiator],
                _actors[recipient],
                draw)
                ? initiator : recipient;
            duration = (draw() % FightDurationChoices + FightMinimumDurationSeconds) * FightMillisecondsPerSecond;
        }
        Contact();

        return new(conversationOutcome, winner, duration);

        void Contact()
        {
            _actors[initiator].RecordEvent(0, 1, recipient);
            _actors[recipient].RecordEvent(0, 1, initiator);
            _actors[initiator].RecordEvent(1, 1, recipient);
            _actors[recipient].RecordEvent(1, 1, initiator);
        }
    }

    internal void CancelPublicFight(CampusSocialOutcome outcome)
    {
        _pendingFights.Remove(outcome);
    }
}
