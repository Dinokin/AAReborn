internal sealed record CampusSpecialAttackRequest(CampusAction Action, int Initiator, int Recipient);

internal sealed record CampusSpecialAttackResolution(bool ReturnToTitle, CampusSpecialRemoval? Removal);

internal sealed partial class CampusSocialState
{
    private const int SpecialAttackLuckyTrait = 37;
    private const int SpecialAttackEvilTrait = 33;
    private const int SpecialAttackEncounterHistory = 19;
    private const int SpecialAttackLoverOpinion = 4;
    private const int SpecialAttackOtherOpinion = 5;
    private const int SpecialAttackContactHistory = 0;
    private const int SpecialAttackConversationHistory = 1;
    private const int SpecialAttackContactValue = 1;

    internal bool CanResolveSpecialAttack(int action, int initiator, int recipient)
    {
        return action is (int)CampusAction.TogetherForever or (int)CampusAction.Murder && initiator != recipient &&
            _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient);
    }

    internal CampusSpecialRemoval[] CompleteSpecialAttack(int action, int initiator, int recipient)
    {
        if (action is not ((int)CampusAction.TogetherForever or (int)CampusAction.Murder) || initiator == recipient ||
            !_actors.TryGetValue(initiator, out var first) || !_actors.TryGetValue(recipient, out var second))
        {
            return [];
        }

        bool firstExempt = first.HasTrait(SpecialAttackLuckyTrait) && !second.HasTrait(SpecialAttackLuckyTrait);
        bool secondExempt = second.HasTrait(SpecialAttackLuckyTrait) && !first.HasTrait(SpecialAttackLuckyTrait);
        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            InjurySeatA = secondExempt ? PendingHomeroomNotices.InjurySeatA : recipient,
            InjurySeatB = firstExempt ? PendingHomeroomNotices.InjurySeatB : initiator,
        };
        var removals = new List<CampusSpecialRemoval>();
        if (!firstExempt)
        {
            var removal = new CampusSpecialRemoval(initiator, (int)NoticeRemovalReason.Initiator);
            removals.Add(removal);
        }

        if (!secondExempt)
        {
            var removal = new CampusSpecialRemoval(recipient, (int)NoticeRemovalReason.Recipient);
            removals.Add(removal);
        }

        return removals.ToArray();
    }

    internal void BeginPlayerSpecialAttack(CampusSpecialAttackRequest request)
    {
        RecordContact(request.Initiator, request.Recipient);
        RecordContact(request.Recipient, request.Initiator);

        void RecordContact(int owner, int other)
        {
            var actor = _actors[owner];
            actor.RecordEvent(SpecialAttackContactHistory, SpecialAttackContactValue, other);
            actor.RecordEvent(SpecialAttackConversationHistory, SpecialAttackContactValue, other);
            actor.RefreshContactHistory(other);
        }
    }

    internal bool PlayerSurvivesSpecialAttack(CampusSpecialAttackRequest request)
    {
        int other = request.Initiator == _playerSeat ? request.Recipient : request.Initiator;

        return _actors[_playerSeat].HasTrait(SpecialAttackLuckyTrait) && !_actors[other].HasTrait(SpecialAttackLuckyTrait);
    }

    internal CampusSpecialAttackResolution CompletePlayerSpecialAttack(CampusSpecialAttackRequest request)
    {
        if (!PlayerSurvivesSpecialAttack(request))
        {
            return new(true, null);
        }

        int other = request.Initiator == _playerSeat ? request.Recipient : request.Initiator;
        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            InjurySeatB = other
        };
        var removal = new CampusSpecialRemoval(other, (int)NoticeRemovalReason.Initiator);

        return new(false, removal);
    }

    internal bool CanPlanSpecialAttack(
        int action,
        int initiator,
        int recipient,
        DayOfWeek weekday,
        CampusPeriod period)
    {
        if (action is not ((int)CampusAction.TogetherForever or (int)CampusAction.Murder) || initiator == recipient ||
            initiator == _playerSeat || period == CampusPeriod.BeforeClass || weekday is DayOfWeek.Friday or DayOfWeek.Saturday ||
            CampusSocialRules.AdditionalFlag("disable_violence") ||
            !_actors.TryGetValue(initiator, out var actor) || !_actors.ContainsKey(recipient) || !actor.HasTrait(SpecialAttackEvilTrait))
        {
            return false;
        }

        if (action == (int)CampusAction.TogetherForever)
        {
            return actor.Opinion(recipient, SpecialAttackLoverOpinion);
        }

        bool hasOtherIntent = _actors.Keys.Any(
            other => actor.Opinion(other, SpecialAttackOtherOpinion));
        bool hasInitiatorHistory = actor.Events(SpecialAttackEncounterHistory).Any(
            entry => entry.Matches(initiator));
        bool hasRecipientHistory = actor.Events(SpecialAttackEncounterHistory).Any(
            entry => entry.Matches(-1, recipient));

        return !actor.Opinion(recipient, SpecialAttackLoverOpinion) && hasOtherIntent && hasInitiatorHistory && hasRecipientHistory;
    }

    internal sealed partial class Actor
    {
        internal void RefreshSpecialAttackOpinions(int target)
        {
            if (!HasOpinion(target))
            {
                return;
            }

            bool loverIntent = HasTrait(SpecialAttackEvilTrait) && HasLover(target) &&
                Opinion(target, ObservedLoverOpinion) && Opinion(target, ObservedLoverLoveOpinion);
            bool otherIntent = HasTrait(SpecialAttackEvilTrait) && Opinion(target, ObservedOtherOpinion) &&
                Opinion(target, ObservedOtherNeutralOpinion);
            SetOpinion(target, SpecialAttackLoverOpinion, loverIntent);
            SetOpinion(target, SpecialAttackOtherOpinion, otherIntent);
        }
    }
}
