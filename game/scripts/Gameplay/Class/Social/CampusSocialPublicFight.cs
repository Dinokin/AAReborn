using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusPublicFightOutcome(CampusSocialOutcome Conversation, int? Winner, int DurationMs);

internal sealed partial class CampusSocialState
{
    private const int FightMinimumDurationSeconds = 10;
    private const int FightDurationChoices = 51;
    private const int FightMillisecondsPerSecond = 1000;
    private const int IgnoredContactEffectRow = -1;

    internal CampusPublicFightOutcome? ResolvePublicFight(
        int initiator,
        int recipient,
        Func<int> draw,
        int conversationRoom,
        int cycleDay,
        int roomOccupants,
        bool witnessedFight = false)
    {
        if (!CanResolveConflict((int)CampusAction.Fight, initiator, recipient))
        {
            return null;
        }

        RecordPublicPairContact(_actors[initiator], _actors[recipient]); //43C610 prelude455610.
        if (HasFightIgnoreHistory(recipient, initiator))
        {
            // 43C610 uses the recipient-only stream and bypasses 43DC30's response history.
            var ignored = new CampusSocialOutcome((int)CampusAction.IgnoredContact, initiator, recipient, (int)CampusResponse.Refused, 0, IgnoredContactEffectRow);

            return new(ignored, null, 0);
        }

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
        RecordPublicPairContact(_actors[initiator], _actors[recipient]);

        return new(conversationOutcome, winner, duration);
    }

    internal void CancelPendingFight(CampusSocialOutcome outcome)
    {
        _pendingFights.Remove(outcome);
    }
}
