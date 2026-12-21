using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusSpecialAttackRequest(CampusAction Action, int Initiator, int Recipient);
internal sealed record CampusSpecialAttackIncident(CampusSpecialAttackRequest Request, Guid InitiatorId, Guid RecipientId);
internal sealed record CampusSpecialAttackResolution(bool ReturnToTitle, CampusSpecialRemoval? Removal);

internal sealed partial class CampusSocialState
{
    private const int SpecialAttackLuckyTrait = 37;
    private const int SpecialAttackEvilTrait = 33;
    private const int SpecialAttackMurderNoticeHistoryType = 19;
    private const int SpecialAttackLoverOpinion = 4;
    private const int SpecialAttackOtherOpinion = 5;
    private const int SpecialAttackContactHistory = 0;
    private const int SpecialAttackConversationHistory = 1;
    private const int SpecialAttackContactValue = 1;

    internal bool CanResolveSpecialAttack(int actionId, int initiator, int recipient) => actionId is (int)CampusAction.TogetherForever or (int)CampusAction.Murder && initiator != recipient && _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient);

    internal CampusSpecialRemoval[] CompleteSpecialAttack(CampusSpecialAttackRequest attack)
    {
        if (attack.Action is not (CampusAction.TogetherForever or CampusAction.Murder) || attack.Initiator == attack.Recipient || !_actors.TryGetValue(attack.Initiator, out Actor? initiatorActor) || !_actors.TryGetValue(attack.Recipient, out Actor? recipientActor))
            return [];

        bool initiatorLucky = initiatorActor.HasTrait(SpecialAttackLuckyTrait);
        bool recipientLucky = recipientActor.HasTrait(SpecialAttackLuckyTrait);
        bool firstExempt = initiatorLucky && !recipientLucky;
        bool secondExempt = recipientLucky && !initiatorLucky;

        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            InjurySeatA = secondExempt ? PendingHomeroomNotices.InjurySeatA : attack.Recipient,
            InjurySeatB = firstExempt ? PendingHomeroomNotices.InjurySeatB : attack.Initiator
        };

        var removals = new List<CampusSpecialRemoval>();
        var incident = new CampusSpecialAttackIncident(attack, initiatorActor.CharacterId, recipientActor.CharacterId);

        if (!firstExempt)
            removals.Add(new CampusSpecialRemoval(attack.Initiator, (int)NoticeRemovalReason.Initiator)
            {
                Attack = incident
            });

        if (!secondExempt)
            removals.Add(new CampusSpecialRemoval(attack.Recipient, (int)NoticeRemovalReason.Recipient)
            {
                Attack = incident
            });

        return removals.ToArray();
    }

    internal void BeginPlayerSpecialAttack(CampusSpecialAttackRequest request)
    {
        RecordContact(request.Initiator, request.Recipient);
        RecordContact(request.Recipient, request.Initiator);

        void RecordContact(int ownerSeat, int counterpartSeat)
        {
            Actor actor = _actors[ownerSeat];
            actor.Status.RecordEvent(SpecialAttackContactHistory, SpecialAttackContactValue, counterpartSeat);
            actor.Status.RecordEvent(SpecialAttackConversationHistory, SpecialAttackContactValue, counterpartSeat);
            actor.RefreshContactHistory(counterpartSeat);
        }
    }

    internal bool PlayerSurvivesSpecialAttack(CampusSpecialAttackRequest request)
    {
        int counterpartSeat = request.Initiator == _playerSeat ? request.Recipient : request.Initiator;

        return _actors[_playerSeat].HasTrait(SpecialAttackLuckyTrait) && !_actors[counterpartSeat].HasTrait(SpecialAttackLuckyTrait);
    }

    internal CampusSpecialAttackResolution ResolvePlayerSpecialAttack(CampusSpecialAttackRequest request)
    {
        if (!PlayerSurvivesSpecialAttack(request))
            return new CampusSpecialAttackResolution(true, null);

        int counterpartSeat = request.Initiator == _playerSeat ? request.Recipient : request.Initiator;

        var counterpartRemoval = new CampusSpecialRemoval(counterpartSeat, (int)NoticeRemovalReason.Initiator)
        {
            Attack = new CampusSpecialAttackIncident(request, _actors[request.Initiator].CharacterId, _actors[request.Recipient].CharacterId),
            PlayerAttack = new CampusPlayerAttackParticipants(new SelectedPlayerIdentity(_playerSeat, _actors[_playerSeat].CharacterId), _actors[counterpartSeat].CharacterId)
        };

        return new CampusSpecialAttackResolution(false, counterpartRemoval);
    }

    internal void RecordPlayerSpecialAttackRemoval(CampusSpecialRemoval removal)
    {
        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            InjurySeatB = removal.Seat
        };
    }

    internal bool CanPlanSpecialAttack(int actionId, int initiator, int recipient, DayOfWeek weekday, CampusPeriod period)
    {
        if (actionId is not ((int)CampusAction.TogetherForever or (int)CampusAction.Murder) || initiator == recipient || initiator == _playerSeat || period == CampusPeriod.BeforeClass || weekday is DayOfWeek.Friday or DayOfWeek.Saturday || CampusSocialRules.AdditionalFlag("disable_violence") || !_actors.TryGetValue(initiator, out Actor? actor) || !_actors.ContainsKey(recipient) || !actor.HasTrait(SpecialAttackEvilTrait))
            return false;

        if (actionId == (int)CampusAction.TogetherForever)
            return actor.Opinion(recipient, SpecialAttackLoverOpinion);

        bool hasOtherIntent = _actors.Keys.Any(opinionTargetSeat => actor.Opinion(opinionTargetSeat, SpecialAttackOtherOpinion));
        var hasInitiatorHistory = false;
        var hasRecipientHistory = false;

        foreach (CampusSocialEvent notice in actor.Status.Events(SpecialAttackMurderNoticeHistoryType))
        {
            hasInitiatorHistory |= notice.Matches(initiator);
            hasRecipientHistory |= notice.Matches(-1, recipient);

            if (hasInitiatorHistory && hasRecipientHistory)
                break;
        }

        return !actor.Opinion(recipient, SpecialAttackLoverOpinion) && hasOtherIntent && hasInitiatorHistory && hasRecipientHistory;
    }
}