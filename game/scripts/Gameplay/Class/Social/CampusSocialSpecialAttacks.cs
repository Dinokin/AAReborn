using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusSpecialAttackRequest(CampusAction Action, int Initiator, int Recipient)
{
    internal CampusAiActivity? RecipientActivity
    {
        get; init;
    }

    internal CampusAiActivity? ActivityFor(int seat)
    {
        if (seat == Initiator)
            return new CampusAiActivity(ActionId: (int)Action, ControllerTargetSeat: Recipient);

        return seat == Recipient ? RecipientActivity : null;
    }
}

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

    internal bool CanResolveSpecialAttack(int actionId, int initiator, int recipient)
    {
        return actionId is (int)CampusAction.TogetherForever or (int)CampusAction.Murder && initiator != recipient &&
            _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient);
    }

    internal CampusSpecialRemoval[] CompleteSpecialAttack(CampusSpecialAttackRequest attack)
    {
        if (attack.Action is not (CampusAction.TogetherForever or CampusAction.Murder) || attack.Initiator == attack.Recipient ||
            !_actors.TryGetValue(attack.Initiator, out var initiatorActor) || !_actors.TryGetValue(attack.Recipient, out var recipientActor))
        {
            return [];
        }

        bool firstExempt = initiatorActor.HasTrait(SpecialAttackLuckyTrait) && !recipientActor.HasTrait(SpecialAttackLuckyTrait);
        bool secondExempt = recipientActor.HasTrait(SpecialAttackLuckyTrait) && !initiatorActor.HasTrait(SpecialAttackLuckyTrait);
        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            InjurySeatA = secondExempt ? PendingHomeroomNotices.InjurySeatA : attack.Recipient,
            InjurySeatB = firstExempt ? PendingHomeroomNotices.InjurySeatB : attack.Initiator,
        };
        var removals = new List<CampusSpecialRemoval>();
        if (!firstExempt)
        {
            removals.Add(new(attack.Initiator, (int)NoticeRemovalReason.Initiator)
            {
                Attack = attack
            });
        }

        if (!secondExempt)
        {
            removals.Add(new(attack.Recipient, (int)NoticeRemovalReason.Recipient)
            {
                Attack = attack
            });
        }

        return removals.ToArray();
    }

    internal void BeginPlayerSpecialAttack(CampusSpecialAttackRequest request)
    {
        RecordContact(request.Initiator, request.Recipient);
        RecordContact(request.Recipient, request.Initiator);

        void RecordContact(int ownerSeat, int counterpartSeat)
        {
            var actor = _actors[ownerSeat];
            actor.RecordEvent(SpecialAttackContactHistory, SpecialAttackContactValue, counterpartSeat);
            actor.RecordEvent(SpecialAttackConversationHistory, SpecialAttackContactValue, counterpartSeat);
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
        {
            return new(true, null);
        }

        int counterpartSeat = request.Initiator == _playerSeat ? request.Recipient : request.Initiator;
        var counterpartRemoval = new CampusSpecialRemoval(counterpartSeat, (int)NoticeRemovalReason.Initiator)
        {
            Attack = request,
            PlayerAttack = new(new(_playerSeat, _actors[_playerSeat].CharacterId), _actors[counterpartSeat].CharacterId)
        };

        return new(false, counterpartRemoval);
    }

    internal void RecordPlayerSpecialAttackRemoval(CampusSpecialRemoval removal)
    {
        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            InjurySeatB = removal.Seat
        };
    }

    internal bool CanPlanSpecialAttack(
        int actionId,
        int initiator,
        int recipient,
        DayOfWeek weekday,
        CampusPeriod period)
    {
        if (actionId is not ((int)CampusAction.TogetherForever or (int)CampusAction.Murder) || initiator == recipient ||
            initiator == _playerSeat || period == CampusPeriod.BeforeClass || weekday is DayOfWeek.Friday or DayOfWeek.Saturday ||
            CampusSocialRules.AdditionalFlag("disable_violence") ||
            !_actors.TryGetValue(initiator, out var actor) || !_actors.ContainsKey(recipient) || !actor.HasTrait(SpecialAttackEvilTrait))
        {
            return false;
        }

        if (actionId == (int)CampusAction.TogetherForever)
        {
            return actor.Opinion(recipient, SpecialAttackLoverOpinion);
        }

        bool hasOtherIntent = _actors.Keys.Any(
            opinionTargetSeat => actor.Opinion(opinionTargetSeat, SpecialAttackOtherOpinion));
        bool hasInitiatorHistory = actor.Events(SpecialAttackMurderNoticeHistoryType).Any(
            murderNoticeEvent => murderNoticeEvent.Matches(initiator));
        bool hasRecipientHistory = actor.Events(SpecialAttackMurderNoticeHistoryType).Any(
            murderNoticeEvent => murderNoticeEvent.Matches(-1, recipient));

        return !actor.Opinion(recipient, SpecialAttackLoverOpinion) && hasOtherIntent && hasInitiatorHistory && hasRecipientHistory;
    }

    internal sealed partial class Actor
    {
        internal void RefreshSpecialAttackOpinions(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
            {
                return;
            }

            bool loverIntent = HasTrait(SpecialAttackEvilTrait) && HasLover(targetSeat) &&
                Opinion(targetSeat, ObservedLoverOpinion) && Opinion(targetSeat, ObservedLoverLoveOpinion);
            bool otherIntent = HasTrait(SpecialAttackEvilTrait) && Opinion(targetSeat, ObservedOtherOpinion) &&
                Opinion(targetSeat, ObservedOtherNeutralOpinion);
            SetOpinion(targetSeat, SpecialAttackLoverOpinion, loverIntent);
            SetOpinion(targetSeat, SpecialAttackOtherOpinion, otherIntent);
        }
    }
}
