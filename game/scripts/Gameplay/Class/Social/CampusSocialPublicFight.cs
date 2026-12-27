using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusPublicFightOutcome(CampusSocialOutcome Conversation, int? Winner, int DurationMs);

internal sealed partial class CampusSocialState
{
    private const int FightMinimumDurationSeconds = 10;
    private const int FightDurationChoices = 51;
    private const int FightMillisecondsPerSecond = 1000;
    private const int IgnoredContactEffectRow = -1;

    private const int FightWinnerEffectRow = 32;
    private const int FightLoserEffectRow = 33;
    private const int FightVictoryCounter = 0;
    private const int FightStyleCount = 3;
    private const int CounterStyleOffset = 2;
    private const int FightStyleAdvantage = 3;
    private readonly HashSet<CampusSocialOutcome> _pendingFights = new(ReferenceEqualityComparer.Instance);

    internal CampusPublicFightOutcome? ResolvePublicFight(int initiator, int recipient, Func<int> draw, int conversationRoom, int cycleDay, int roomOccupants, bool witnessedFight = false)
    {
        if (!CanResolveConflict((int)CampusAction.Fight, initiator, recipient))
            return null;

        RecordPublicPairContact(_actors[initiator], _actors[recipient]); //43C610 prelude455610.

        if (HasAcceptedIgnoreRequest(recipient, initiator))
        {
            // 43C610 uses the recipient-only stream and bypasses 43DC30's response history.
            var ignored = new CampusSocialOutcome((int)CampusAction.IgnoredContact, initiator, recipient, (int)CampusResponse.Refused, 0, IgnoredContactEffectRow);

            return new CampusPublicFightOutcome(ignored, null, 0);
        }

        CampusSocialOutcome? conversationOutcome = ResolveConflict((int)CampusAction.Fight, initiator, recipient, draw: draw, conversationRoom: conversationRoom, cycleDay: cycleDay, roomOccupants: roomOccupants, witnessedFight: witnessedFight);

        if (conversationOutcome is null)
            return null;

        int? winner = null;
        var duration = 0;

        if (conversationOutcome.Response == (int)CampusResponse.Accepted)
        {
            //5881C0 draws winner (ties only), then10..60-second duration at
            //43EC90 construction, before the later43DC30 contact prelude.
            winner = InitiatorWinsFight(_actors[initiator], _actors[recipient], draw) ? initiator : recipient;
            duration = (draw() % FightDurationChoices + FightMinimumDurationSeconds) * FightMillisecondsPerSecond;
        }

        RecordPublicPairContact(_actors[initiator], _actors[recipient]);

        return new CampusPublicFightOutcome(conversationOutcome, winner, duration);
    }

    internal void CancelPendingFight(CampusSocialOutcome outcome)
    {
        _pendingFights.Remove(outcome);
    }

    internal int? CompleteFight(CampusSocialOutcome outcome, Func<int>? draw = null, int? predeterminedWinner = null)
    {
        if (!_pendingFights.Remove(outcome) || !_actors.TryGetValue(outcome.InitiatorSeat, out Actor? initiator) || !_actors.TryGetValue(outcome.RecipientSeat, out Actor? recipient) || GetRules() is not { } rules || LoadActivityRelationships() is not { } rows)
            return null;

        draw ??= CampusRandom.Draw;
        bool initiatorWon = predeterminedWinner is { } selected ? selected == initiator.Seat : InitiatorWinsFight(initiator, recipient, draw);
        Actor winner = initiatorWon ? initiator : recipient;
        Actor loser = initiatorWon ? recipient : initiator;
        // 0x45CB40 invokes 0x543120 and 0x53DE00 for the participants in initiator order.
        ApplyResult(initiator, recipient, initiatorWon);
        bool recipientWon = !initiatorWon;
        ApplyResult(recipient, initiator, recipientWon);
        int initiatorMoodRow = initiatorWon ? FightWinnerEffectRow : FightLoserEffectRow;
        rules.ApplyTrainingMood(initiatorMoodRow, initiator, draw);
        int recipientMoodRow = initiatorWon ? FightLoserEffectRow : FightWinnerEffectRow;
        rules.ApplyTrainingMood(recipientMoodRow, recipient, draw);
        loser.SetOpinion(winner.Seat, 0x48, true);
        loser.RefreshGrievance(winner.Seat);
        int initiatorHistoryResult = initiatorWon ? 0 : 1;
        initiator.Status.RecordEvent(30, initiatorHistoryResult, initiator.Seat, recipient.Seat);
        int recipientHistoryResult = initiatorWon ? 1 : 0;
        recipient.Status.RecordEvent(30, recipientHistoryResult, initiator.Seat, recipient.Seat);
        winner.Status.IncrementFixedCounter(FightVictoryCounter);

        return winner.Seat;

        void ApplyResult(Actor owner, Actor other, bool won)
        {
            int[] effectPoints = rows[won ? FightWinnerEffectRow : FightLoserEffectRow];
            CampusSocialRelation relationship = _relationships[(owner.Seat, other.Seat)];
            rules.ApplyRelationshipValues(effectPoints, owner, other, relationship, draw);
        }
    }

    internal int FightStyle(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? FightStyle(actor) : 0;

    internal int LiveVictoryCount(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Status.FixedCounter(FightVictoryCounter) : 0;

    private static bool InitiatorWinsFight(Actor initiator, Actor recipient, Func<int> draw)
    {
        // 0x5881C0 gives three points for a winning fighting style, then compares Strength grades.
        int firstStyle = FightStyle(initiator);
        int secondStyle = FightStyle(recipient);
        int difference = initiator.Grades[1] - recipient.Grades[1];

        if ((firstStyle + CounterStyleOffset) % FightStyleCount == secondStyle)
            difference += FightStyleAdvantage;

        if ((secondStyle + CounterStyleOffset) % FightStyleCount == firstStyle)
            difference -= FightStyleAdvantage;

        return difference == 0 ? draw() % 2 == 0 : difference > 0;
    }

    private static int FightStyle(Actor actor)
    {
        int style = RosterCard.ReadFightingStyle(actor.Card);

        return style < FightStyleCount ? style : 0;
    }
}