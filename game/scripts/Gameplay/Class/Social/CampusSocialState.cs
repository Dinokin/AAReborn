using System.Buffers.Binary;

internal readonly record struct CampusHomeStudyTargetState(
    int DaysLovers,
    int PairCount,
    int Compatibility,
    bool HasAgreement);

internal sealed record CampusSocialOutcome(
    int Action,
    int InitiatorSeat,
    int RecipientSeat,
    int Response,
    int Score,
    int EffectRow,
    int? AboutSeat = null)
{
    internal CampusEncounterReplyFlags ReplyFlags
    {
        get; set;
    }
}

internal sealed partial class CampusSocialState
{
    private const int SocialMaximumRefusals = 3;
    private const int SocialDefaultMoodAxis = 8;
    private const int SocialDefaultOrdinalTrait = 2;
    private const int SocialLowRankMaximum = 60;
    private const int SocialMiddleRankMaximum = 200;
    private const int SocialHighRankMaximum = 600;
    private const int SocialTopRankMaximum = 800;
    private const int SocialLovePopularityWeight = 2;
    private const int FirstSoloTrainingAction = 108;
    private const int LastSoloTrainingAction = 110;
    private readonly Dictionary<int, Actor> _actors = new();
    private readonly Dictionary<(int OwnerSeat, int OtherSeat), CampusSocialRelation> _relationships = new();
    private readonly Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> _recent = new();
    private readonly Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> _daily = new();
    private readonly Func<string, string, byte[]?> _read;
    private CampusSocialRules? _rules;
    private bool _loadedRules;
    private int _playerSeat = -1;
    private IReadOnlyList<Club> _clubs = [];
    internal AauModuleRuntime? Modules
    {
        get; set;
    }
    internal CampusSchoolDay? SchoolDay
    {
        get; set;
    }

    internal CampusSocialState(Func<string, string, byte[]?>? read = null)
    {
        _read = read ?? ((pack, member) => Assets.Instance.ReadMember(pack, member));
    }

    internal bool SupportsAction(int action)
    {
        return CampusSocialRules.Supports(action);
    }

    internal bool CanAttempt(int action, int initiatorSeat, int recipientSeat)
    {
        return (initiatorSeat != _playerSeat || CampusSocialRules.AdditionalFlag("pc_auto_mode")) &&
        (recipientSeat != _playerSeat || CampusSocialRules.AdditionalFlag("pc_auto_mode") || CanApproachPlayer(action)) &&
        CanConverse(action, initiatorSeat, recipientSeat);
    }

    private bool CanConverse(int action, int initiatorSeat, int recipientSeat)
    {
        return SupportsAction(action) && initiatorSeat != recipientSeat &&
        _actors.ContainsKey(initiatorSeat) && _actors.ContainsKey(recipientSeat) &&
        (action != (int)CampusAction.SpreadBadRumor || !CampusSocialRules.AdditionalFlag("disable_insults_and_rumors")) &&
        GetRules()?.SupportsActiveCoefficients(action) == true;
    }

    internal bool CanAttemptAbout(
        int action,
        int initiatorSeat,
        int recipientSeat,
        int aboutSeat)
    {
        return action is >= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove && CanDiscuss(
            action,
            initiatorSeat,
            recipientSeat,
            aboutSeat) &&
        CanAttempt(action, initiatorSeat, recipientSeat);
    }

    private bool CanDiscuss(
        int action,
        int initiator,
        int recipient,
        int subject)
    {
        return (action == (int)CampusAction.AskAboutLove || subject != initiator) && subject != recipient && _actors.ContainsKey(subject);
    }

    internal bool CanPlayerConverse(int action, int recipient, int? subject = null)
    {
        return CanConverse(action, _playerSeat, recipient) &&
        (action is >= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove
            ? subject is { } seat && CanDiscuss(
                action,
                _playerSeat,
                recipient,
                seat)
            : subject is null);
    }

    internal CampusSocialOutcome? ResolvePlayerConversation(
        int action,
        int recipient,
        int? subject,
        ClassData? details = null,
        CampusPeriod period = CampusPeriod.Home,
        Action<CampusSocialOutcome>? beforeEffects = null)
    {
        if (!CanPlayerConverse(action, recipient, subject))
        {
            return null;
        }

        return ResolvePair(
            action,
            _playerSeat,
            recipient,
            subject,
            null,
            beforeEffects,
            details: details,
            period: period);
    }

    internal void RecordConversationContact(int initiator, int recipient)
    {
        RecordPublicPairContact(initiator, recipient);
        _actors[initiator].RefreshContactHistory(recipient);
        _actors[recipient].RefreshContactHistory(initiator);
    }

    private static bool CanApproachPlayer(int action)
    {
        return !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action") &&
        action is >= (int)CampusAction.Encourage and <= (int)CampusAction.GoHome or (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.SpecialDoorEncounter;
    }

    internal CampusSocialOutcome? ResolveIncomingConversation(
        int action,
        int initiator,
        int? subject,
        int response,
        ClassData? details = null,
        CampusPeriod period = CampusPeriod.Home)
    {
        bool validSubject = action is >= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove
            ? subject is { } seat && CanDiscuss(
                action,
                initiator,
                _playerSeat,
                seat)
            : subject is null;

        if (response is not (>= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon) || !validSubject)
            return null;

        bool canAttempt = action == (int)CampusAction.SpecialDoorEncounter
            ? initiator != _playerSeat && CanApproachPlayer(action) && _actors.ContainsKey(initiator) && _actors.ContainsKey(_playerSeat) && GetRules() is not null
            : CanAttempt(action, initiator, _playerSeat);

        return canAttempt
            ? ResolvePair(
                action,
                initiator,
                _playerSeat,
                subject,
                null,
                null,
                response,
                details,
                period) : null;
    }

    internal CampusSocialOutcome? ResolveAbout(
        int action,
        int initiatorSeat,
        int recipientSeat,
        int aboutSeat,
        Func<int>? draw = null,
        Action<CampusSocialOutcome>? beforeEffects = null)
    {
        return CanAttemptAbout(
            action,
            initiatorSeat,
            recipientSeat,
            aboutSeat)
            ? ResolvePair(
                action,
                initiatorSeat,
                recipientSeat,
                aboutSeat,
                draw,
                beforeEffects) : null;
    }

    internal CampusSocialOutcome? Resolve(
        int action,
        int initiatorSeat,
        int recipientSeat,
        Func<int>? draw = null,
        Action<CampusSocialOutcome>? beforeEffects = null)
    {
        return action is not (>= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove) && CanAttempt(action, initiatorSeat, recipientSeat)
            ? ResolvePair(
                action,
                initiatorSeat,
                recipientSeat,
                null,
                draw,
                beforeEffects) : null;
    }

    internal CampusSocialOutcome? ResolveNpcConversation(
        int action,
        int initiatorSeat,
        int recipientSeat,
        ClassData details,
        CampusPeriod period,
        Func<int> draw,
        Action<CampusSocialOutcome> beforeEffects)
    {
        return action is not (>= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove) && CanAttempt(action, initiatorSeat, recipientSeat)
            ? ResolvePair(
                action,
                initiatorSeat,
                recipientSeat,
                null,
                draw,
                beforeEffects,
                details: details,
                period: period) : null;
    }

    private CampusSocialOutcome? ResolvePair(
        int action,
        int initiatorSeat,
        int recipientSeat,
        int? aboutSeat,
        Func<int>? draw,
        Action<CampusSocialOutcome>? beforeEffects,
        int? playerResponse = null,
        ClassData? details = null,
        CampusPeriod period = CampusPeriod.Home)
    {
        if (_rules is not { } rules)
        {
            return null;
        }

        draw ??= Draw;
        var initiator = _actors[initiatorSeat];
        var recipient = _actors[recipientSeat];
        if (!initiator.IsPlayer && !recipient.IsPlayer)
        {
            RecordPublicPairContact(initiatorSeat, recipientSeat);
        }
        var towardInitiator = _relationships[(recipientSeat, initiatorSeat)];
        var towardRecipient = _relationships[(initiatorSeat, recipientSeat)];
        var subject = aboutSeat is { } subjectSeat ? _actors[subjectSeat] : null;
        CampusSocialRelation? recipientTowardSubject = null;
        if (subject is not null)
        {
            var subjectKey = (recipientSeat, subject.Seat);
            recipientTowardSubject = _relationships.GetValueOrDefault(subjectKey);
        }
        CampusSocialRelation? initiatorTowardSubject = null;
        if (subject is not null)
        {
            var subjectKey = (initiatorSeat, subject.Seat);
            initiatorTowardSubject = _relationships.GetValueOrDefault(subjectKey);
        }
        bool aboutIsInitiator = subject == initiator;
        var attemptKey = (initiatorSeat, recipientSeat, action);
        var prior = _recent.GetValueOrDefault(attemptKey);
        bool recipientCompletedGroupLunch = HasGroupCompletion(recipientSeat, (int)CampusAction.GroupHaveLunch);
        bool recipientCompletedGroupRest = HasGroupCompletion(recipientSeat, (int)CampusAction.GroupTakeRest);
        int invitationRow = -1;
        if (action >= (int)CampusAction.StudyTogether)
        {
            var outstanding = recipient.Status.OtherInvitations(initiatorSeat).ToArray();
            if (outstanding.Length != 0)
            {
                bool hasUnlovedInvitation = outstanding.Any(
                    HasUnlovedInvitation);
                invitationRow = hasUnlovedInvitation ? 38 : 39;
            }
        }

        int refusalCount = (int)Math.Min(SocialMaximumRefusals, prior.Refusals);
        int initiatorPopularityTier = CalculatePopularityTier(initiatorSeat);
        var weekday = details?.Weekday ?? DayOfWeek.Monday;
        int cycleDay = details?.CycleDay ?? 1;
        int priorAttemptCount = (int)Math.Min(int.MaxValue, prior.Total);
        bool recipientHighestVirtueLovesInitiatorMost = action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter && recipient.Virtue == 4 && IsHighestLove(recipientSeat, initiatorSeat);
        bool specialDoor = action == (int)CampusAction.SpecialDoorEncounter;
        int score = specialDoor ? 0 : rules.Score(
            action,
            initiator,
            recipient,
            towardInitiator,
            refusalCount,
            initiatorPopularityTier,
            HadAcceptedTalk,
            invitationRow,
            recipientCompletedGroupLunch,
            recipientCompletedGroupRest,
            aboutSeat,
            recipientTowardSubject,
            period,
            weekday,
            cycleDay,
            priorAttemptCount,
            SchoolDay,
            recipientHighestVirtueLovesInitiatorMost);
        // 0x5889e0 preserves zero chances and uses the normal guaranteed score for Grumble.
        if (score != 0 && initiator.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
        {
            score = action == (int)CampusAction.Grumble ? GuaranteedResponseChance : ForcedPlayerResponseChance;
        }

        int response = playerResponse ?? (int)CampusResponse.Refused;
        if (playerResponse is null && score > 0 && draw() % ResponseLotterySize <= score)
        {
            response = (int)CampusResponse.Accepted;
            if (score < GuaranteedResponseChance && recipient.HasTrait(PardonTraitIndex))
            {
                int ignoreDraw = draw();
                if (rules.Ignores(action, ignoreDraw))
                {
                    response = (int)CampusResponse.Pardon;
                }
            }
        }
        else if (playerResponse is null && score <= 0)
        {
            _ = draw();
        }

        AauNpcResponse? reply = null;
        if (!playerResponse.HasValue && Modules is { } modules && (modules.HasSubscribers(AauEventId.NpcResponse) || modules.HasSubscribers(AauEventId.NpcAfterResponse)))
        {
            reply = new AauNpcResponse(initiatorSeat, action, response, score);
            modules.Dispatch(new(AauEventId.NpcResponse, recipientSeat)
            {
                Reply = reply,
                Draw = draw
            });
            reply.Commit();
            response = reply.EffectiveResponse;
            score = reply.EffectiveChance;
        }

        int completedAction = action;
        bool manualPlayerPair = !CampusSocialRules.AdditionalFlag("pc_auto_mode") && (initiator.IsPlayer || recipient.IsPlayer);
        if (manualPlayerPair && action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter)
        {
            var homeStudy = new CampusSocialOutcome(
                action,
                initiatorSeat,
                recipientSeat,
                response,
                score,
                NoHomeStudyEffectRow);
            completedAction = NormalizeManualHomeStudy(homeStudy, playerResponse.HasValue).Action;
            if (playerResponse.HasValue)
            {
                action = completedAction;
            }
        }

        bool campusTime = details is not null && IsCampusTime(details, period);
        //458D70 commits the manual answer before542FD0/53C5F0 read the
        //transient action counters.587C00/588A80 reads them before the tally.
        if (playerResponse.HasValue)
        {
            RecordOutcome();
        }

        int relationshipEffectRow = RelationshipRow();
        if (playerResponse.HasValue)
        {
            Relationship(initiatorOwns: false);
            Relationship(initiatorOwns: true);
            Mood(initiatorOwns: false);
            Mood(initiatorOwns: true);
        }
        else
        {
            Relationship(initiatorOwns: true);
            Relationship(initiatorOwns: false);
            Mood(initiatorOwns: true);
            Mood(initiatorOwns: false);
        }

        var outcome = new CampusSocialOutcome(
            completedAction,
            initiatorSeat,
            recipientSeat,
            response,
            score,
            relationshipEffectRow,
            aboutSeat);
        beforeEffects?.Invoke(outcome);
        if (!playerResponse.HasValue)
        {
            RecordOutcome();
        }

        initiator.RefreshContactHistory(recipientSeat);
        recipient.RefreshContactHistory(initiatorSeat);
        recipient.RefreshGrievance(initiatorSeat);
        RefreshAcceptedAgreementOpinions(initiator, recipient, response);
        // 43CDBB and 43CDE9 refresh encounter interest even when a reply has no relationship effects.
        if (!manualPlayerPair)
            RefreshEncounterOpinions(initiator, recipient);

        if (reply is not null)
            Modules?.Dispatch(new(AauEventId.NpcAfterResponse, recipientSeat)
            {
                Reply = reply,
                Draw = draw
            });

        return outcome;

        bool RepeatedRefusal()
        {
            uint attempts = _recent.GetValueOrDefault(attemptKey).Total;

            return response == (int)CampusResponse.Refused && action != (int)CampusAction.Grumble && unchecked(attempts + 1) >= RepeatedAttemptBoundary;
        }

        bool HasUnlovedInvitation(int invitedSeat)
        {
            var invitationKey = (recipientSeat, invitedSeat);
            bool hasRelation = _relationships.TryGetValue(invitationKey, out var relation);

            return hasRelation && relation!.Levels[0] != 0 && relation.Levels[1] != 0;
        }

        bool HadAcceptedTalk(int talk)
        {
            var talkKey = (recipientSeat, initiatorSeat, talk);
            var talkAttempts = _recent.GetValueOrDefault(talkKey);

            return talkAttempts.Acceptances > 0;
        }

        int RelationshipRow()
        {
            bool repeated = RepeatedRefusal();
            if (specialDoor && response == (int)CampusResponse.Refused && !repeated)
                return SpecialDoorRelationshipRow;

            return CampusSocialRules.EffectRow(
                action,
                response,
                repeated,
                towardInitiator,
                recipientCompletedGroupLunch,
                campusTime);
        }

        void Relationship(bool initiatorOwns)
        {
            var relationshipOwner = initiatorOwns ? initiator : recipient;
            var relationshipTarget = initiatorOwns ? recipient : initiator;
            var relation = initiatorOwns ? towardRecipient : towardInitiator;
            var toSubject = initiatorOwns ? initiatorTowardSubject : recipientTowardSubject;
            int effectRow = RelationshipRow();
            int block = initiatorOwns ? InitiatorRelationshipBlock : RecipientRelationshipBlock;
            bool appliedRelationship = false;
            if (effectRow >= 0)
            {
                appliedRelationship = rules.ApplyRelationship(
                    effectRow,
                    block,
                    relationshipOwner,
                    relationshipTarget,
                    relation,
                    draw);
            }

            if (!appliedRelationship && subject is not null)
            {
                rules.ApplyAboutRelationship(
                    action,
                    response,
                    initiatorOwns,
                    aboutIsInitiator,
                    relationshipOwner,
                    relationshipTarget,
                    subject,
                    relation,
                    toSubject,
                    draw);
            }
        }

        void Mood(bool initiatorOwns)
        {
            //53C7A0 emits69 while selecting each repeated-refusal mood row;
            //its native union policy makes the second emission idempotent.
            bool repeated = RepeatedRefusal();
            if (repeated)
            {
                recipient.RecordEvent(RepeatedRefusalHistoryType, 0, initiatorSeat);
            }

            int effectRow;
            if (response == (int)CampusResponse.Pardon)
            {
                effectRow = PardonMoodRow;
            }
            else if (repeated)
            {
                effectRow = RepeatedMoodRow;
            }
            else if (specialDoor && response == (int)CampusResponse.Refused)
            {
                effectRow = SpecialDoorMoodRow;
            }
            else
            {
                effectRow = CampusSocialRules.EffectRow(
                    action,
                    response,
                    false,
                    towardInitiator,
                    recipientCompletedGroupLunch,
                    campusTime);
            }

            var moodOwner = initiatorOwns ? initiator : recipient;
            var sourceActor = initiatorOwns ? recipient : initiator;
            var relation = initiatorOwns ? towardRecipient : towardInitiator;
            var toSubject = initiatorOwns ? initiatorTowardSubject : recipientTowardSubject;
            int block = initiatorOwns ? InitiatorMoodBlock : RecipientMoodBlock;
            bool appliedMood = false;
            if (effectRow >= 0)
            {
                appliedMood = rules.ApplyMood(
                    effectRow,
                    block,
                    moodOwner,
                    draw,
                    sourceActor);
            }

            if (!appliedMood && subject is not null)
            {
                rules.ApplyAboutMood(
                    action,
                    response,
                    initiatorOwns,
                    aboutIsInitiator,
                    moodOwner,
                    sourceActor,
                    relation,
                    toSubject,
                    draw);
            }
        }

        void RecordOutcome()
        {
            RecordPublicPairContact(initiatorSeat, recipientSeat);
            // 455760 records ordinary outcomes before 5193F0/519390 advance the action tallies.
            if (action == (int)CampusAction.Apologize)
            {
                initiator.Status.ResolveApology(initiatorSeat, recipientSeat);
                recipient.Status.ResolveApology(initiatorSeat, recipientSeat);
                if (response == (int)CampusResponse.Accepted)
                {
                    recipient.ClearApologyFlags(initiatorSeat);
                }
            }

            if (response == (int)CampusResponse.Pardon)
            {
                recipient.RecordEvent(PardonHistoryType, 1, initiatorSeat);
            }

            if (subject is not null)
            {
                int aboutHistoryType = action switch
                {
                    (int)CampusAction.SpreadGoodRumor => 59,
                    (int)CampusAction.GetAlongWithSomeone => 62,
                    (int)CampusAction.WantToGetAlongWithSomeone => 61,
                    (int)CampusAction.SpreadBadRumor => 60,
                    _ => 63
                };
                initiator.RecordEvent(
                    aboutHistoryType,
                    response,
                    initiatorSeat,
                    recipientSeat,
                    subject.Seat);
                recipient.RecordEvent(
                    aboutHistoryType,
                    response,
                    initiatorSeat,
                    recipientSeat,
                    subject.Seat);
                bool manualPlayerAnswer = recipient.IsPlayer && !CampusSocialRules.AdditionalFlag("pc_auto_mode");
                if (action == (int)CampusAction.AskAboutLove && response == (int)CampusResponse.Accepted && !aboutIsInitiator && initiator.HasLover(recipientSeat) && (manualPlayerAnswer || recipientTowardSubject?.Levels[0] == 0))
                {
                    initiator.RecordRomanticConcern(recipientSeat);
                }
            }

            if (action is (int)CampusAction.GoToClass or (int)CampusAction.GoHome && response == (int)CampusResponse.Accepted)
            {
                int travelHistoryType = action == (int)CampusAction.GoToClass ? 32 : 33;
                initiator.RecordEvent(
                    travelHistoryType,
                    0,
                    initiatorSeat,
                    recipientSeat);
                recipient.RecordEvent(
                    travelHistoryType,
                    0,
                    initiatorSeat,
                    recipientSeat);
            }

            initiator.Status.RecordAction(
                recipientSeat,
                completedAction,
                response,
                sent: true);
            recipient.Status.RecordAction(
                initiatorSeat,
                completedAction,
                response,
                sent: false);
            var completedKey = (initiatorSeat, recipientSeat, completedAction);
            _recent[completedKey] = _recent.GetValueOrDefault(completedKey).Add(response);
            _daily[completedKey] = _daily.GetValueOrDefault(completedKey).Add(response);
        }
    }

    internal int MoodAxis(int seat)
    {
        return _actors.TryGetValue(seat, out var actor) ? actor.Mood.Mode : SocialDefaultMoodAxis;
    }

    internal int PopularityTier(int seat)
    {
        return CalculatePopularityTier(seat);
    }

    internal int? LeadingRelationshipAxis(int ownerSeat, int otherSeat)
    {
        var relationshipKey = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(relationshipKey, out var relation) ? relation.LeadingAxis : null;
    }

    internal int Sociability(int seat)
    {
        return _actors.TryGetValue(seat, out var actor) ? actor.Sociability : SocialDefaultOrdinalTrait;
    }

    internal int Virtue(int seat)
    {
        return _actors.TryGetValue(seat, out var actor) ? actor.Virtue : SocialDefaultOrdinalTrait;
    }

    internal int Orientation(int seat)
    {
        return _actors.TryGetValue(seat, out var actor) ? actor.Orientation : SocialDefaultOrdinalTrait;
    }

    internal int AbilityGrade(int seat, int abilityKind)
    {
        return _actors.TryGetValue(seat, out var actor) && (uint)abilityKind < OrdinaryAbilityCount
        ? actor.Grades[abilityKind] : 0;
    }

    internal int StaminaCapacity(int seat)
    {
        return _actors.GetValueOrDefault(seat)?.StaminaCapacity() ?? 0;
    }

    internal int Stamina(int seat)
    {
        return _actors.GetValueOrDefault(seat)?.Stamina ?? 0;
    }

    internal void SetStamina(int seat, int stamina)
    {
        if (_actors.TryGetValue(seat, out var actor))
            actor.Stamina = stamina;
    }

    internal bool HasTrait(int seat, int nativeIndex)
    {
        return _actors.TryGetValue(seat, out var actor) && actor.HasTrait(nativeIndex);
    }

    internal int RelationshipLevel(int ownerSeat, int otherSeat, int axis)
    {
        var relationshipKey = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(relationshipKey, out var relationship) && (uint)axis < OrdinaryRelationshipAxisCount
            ? relationship.Levels[axis] : OrdinaryNeutralLevel;
    }

    internal int RelationshipCount(int ownerSeat, int otherSeat, int axis)
    {
        var relationshipKey = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(relationshipKey, out var relationship) && (uint)axis < OrdinaryRelationshipAxisCount
            ? relationship.Counts[axis] : 0;
    }

    internal bool HasRecentAction(int actorSeat, int recipientSeat, int action)
    {
        var actionHistoryKey = (actorSeat, recipientSeat, action);

        return _recent.ContainsKey(actionHistoryKey);
    }

    internal int RecentRefusals(int actorSeat, int recipientSeat, int action)
    {
        var actionHistoryKey = (actorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(actionHistoryKey).Refusals;
    }

    internal int RecentAcceptances(int actorSeat, int recipientSeat, int action)
    {
        var actionHistoryKey = (actorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(actionHistoryKey).Acceptances;
    }

    internal int RecentAttempts(int initiatorSeat, int recipientSeat, int action)
    {
        var actionHistoryKey = (initiatorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(actionHistoryKey).Total;
    }

    internal CampusActionRecord StoredConversation(
        int ownerSeat,
        int counterpartSeat,
        int action,
        bool sent)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) ? actor.Status.ActionHistory(counterpartSeat, action, sent) : default;
    }

    internal CampusHomeStudyTargetState HomeStudyTargetState(int ownerSeat, int counterpartSeat)
    {
        if (!_actors.TryGetValue(ownerSeat, out var actor))
        {
            return default;
        }

        int daysLovers = actor.DaysLovers(counterpartSeat);
        int pairCount = actor.Status.PairEncounterCount(counterpartSeat);
        int compatibility = actor.CompatibilityWith(counterpartSeat);
        bool hasAgreement = actor.Status.EncounterAgreement(0, counterpartSeat) is not null ||
            actor.Status.EncounterAgreement(1, counterpartSeat) is not null;

        return new(
            daysLovers,
            pairCount,
            compatibility,
            hasAgreement);
    }

    internal bool HasDailyAcceptedSent(int ownerSeat, int action)
    {
        return _daily.Any(
            dailyAction => dailyAction.Key.Initiator == ownerSeat && dailyAction.Key.Action == action && dailyAction.Value.Acceptances != 0);
    }

    internal bool HasDailyReceived(
        int ownerSeat,
        int action,
        int? sender = null,
        bool acceptedOnly = false)
    {
        return _daily.Any(
            dailyAction => dailyAction.Key.Recipient == ownerSeat && dailyAction.Key.Action == action &&
            (sender is null || dailyAction.Key.Initiator == sender) && (!acceptedOnly || dailyAction.Value.Acceptances != 0));
    }

    internal bool HasDailyAcceptedReceived(int ownerSeat, int action)
    {
        return HasDailyReceived(ownerSeat, action, acceptedOnly: true);
    }

    internal bool HasStatusSeatFlag(int ownerSeat, int flaggedSeat)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && actor.Status.HasSeatFlag(flaggedSeat);
    }

    internal bool HasLover(int ownerSeat, int loverSeat)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && actor.HasLover(loverSeat);
    }

    internal bool HasOtherLover(int ownerSeat, int excludedSeat)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && Enumerable.Range(0, GameSession.SeatCount).Any(
            seat => seat != excludedSeat && actor.HasLover(seat));
    }

    internal IEnumerable<CampusSocialEvent> History(int ownerSeat, int historyType)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) ? actor.Events(historyType) : [];
    }

    internal bool HasHistoryEvent(
        int ownerSeat,
        int historyType,
        int? historyValue,
        int? maxClass,
        params int[] seats)
    {
        return History(ownerSeat, historyType).Any(
            historyEvent => (historyValue is null || historyEvent.Payload == historyValue) &&
            (maxClass is null || historyEvent.Class <= maxClass) && seats.Select(
                (seat, index) => (seat, index)).All(
                    pair =>
                pair.seat < 0 || pair.index < historyEvent.Seats.Length && historyEvent.Seats[pair.index] == pair.seat));
    }

    internal bool HasHistorySeat(
        int ownerSeat,
        int historyType,
        int maxClass,
        int participantSeat)
    {
        return History(ownerSeat, historyType).Any(
            historyEvent =>
            {
                if (historyEvent.Class > maxClass)

                    return false;

                byte historySeat = (byte)participantSeat;

                return historyEvent.Seats.Contains(historySeat);
            });
    }

    internal bool HasOpinionFlag(int ownerSeat, int otherSeat, int nativeByteOffset)
    {
        return _actors.TryGetValue(ownerSeat, out var opinionOwner) && opinionOwner.Opinion(otherSeat, nativeByteOffset);
    }

    internal bool HasApologyCause(int actorSeat, int targetSeat)
    {
        if (!_actors.TryGetValue(actorSeat, out var actor) || !_actors.TryGetValue(targetSeat, out var targetActor))
        {
            return false;
        }

        if (targetActor.Opinion(actorSeat, 6) || actor.HasEvent(
            22,
            0,
            null,
            actorSeat,
            targetSeat) ||
            actor.HasEvent(
                29,
                null,
                2,
                actorSeat,
                targetSeat) ||
            actor.HasLover(targetSeat) && targetActor.Events(7).Any(
                loverHistoryEvent =>
                {
                    if (loverHistoryEvent.Class >= DayHistoryClass)

                        return false;

                    byte historySeat = (byte)actorSeat;

                    return loverHistoryEvent.Seats.Contains(historySeat);
                }))
        {
            return true;
        }

        // Target predicates 12 and 360 each gate Apologize in the original action matrix.
        var conversationContestedPartyEvents = actor.Events(24);
        var encounterContestedPartyEvents = actor.Events(26);
        var events = conversationContestedPartyEvents.Concat(encounterContestedPartyEvents);
        bool earlyDisagreement = events.Any(
            disagreementEvent => disagreementEvent.Class < 2 &&
            (disagreementEvent.Payload == 0 && disagreementEvent.Matches(-1, targetSeat) || disagreementEvent.Payload == 1 && disagreementEvent.Matches(targetSeat)));
        bool lateDisagreement = events.Any(
            disagreementEvent => disagreementEvent.Class < 3 && disagreementEvent.Payload != targetSeat && disagreementEvent.Payload != -1 &&
            (disagreementEvent.Matches(targetSeat) || disagreementEvent.Matches(-1, targetSeat)));

        return earlyDisagreement && lateDisagreement;
    }

    internal void BeginPeriod()
    {
        _recent.Clear();
        _pendingFights.Clear();
        _pendingEncounters.Clear();
        ClearGroupState();
    }

    partial void ClearGroupState();

    internal void AdvancePeriod()
    {
        BeginPeriod();
        foreach (var actor in _actors.Values)
        {
            actor.Status.Age(2);
        }
    }

    internal void AdvanceDay(DayOfWeek weekday = DayOfWeek.Sunday, Func<int>? draw = null)
    {
        draw ??= Draw;
        BeginPeriod();
        _daily.Clear();
        foreach (var actor in _actors.Values)
        {
            ApplyDayEffects(actor, weekday, draw);
            if (weekday == DayOfWeek.Monday)
            {
                bool exempt = actor.HasTrait(PregnancyAsexualTrait);
                actor.Status.AdvancePregnancy(
                    exempt,
                    draw);
            }

            actor.Status.Age(DayHistoryClass);
            ClearPeriodMoodSourcesForDay(actor);
            actor.AdvanceLoverDays();
            actor.GustOccurred = false;
        }

        _initialDay = false;
    }

    internal void AgeSelectionHistory(int seat)
    {
        if (_actors.TryGetValue(seat, out var actor))
        {
            actor.Status.Age(1);
        }
    }

    internal int? CompleteTraining(int seat, int action, Func<int> draw)
    {
        if (action is < FirstSoloTrainingAction or > LastSoloTrainingAction || seat == GameSession.TeacherSeat ||
            seat == _playerSeat && !CampusSocialRules.AdditionalFlag("pc_auto_mode") ||
            !_actors.TryGetValue(seat, out var actor) || GetRules() is not { } rules)
        {
            return null;
        }

        int clubCategory = (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;

        global::CampusSocialRules trainingRules = rules;
        int trainingKind = action - FirstSoloTrainingAction;

        return trainingRules.CompleteTraining(
            trainingKind,
            clubCategory,
            actor,
            draw);
    }

    internal void Load(ClassData? classData)
    {
        _highestPopularityTier = UnknownPopularityTier;
        _mostPopularSeats.Clear();
        AiActivitySource = null;
        SchoolDay = null;
        ClearSpecialNotices();
        _actors.Clear();
        _relationships.Clear();
        _daily.Clear();
        BeginPeriod();
        LoadDayState(classData);
        SyncRoster(classData);
    }

    internal void SyncRoster(ClassData? classData, bool newcomers = false)
    {
        _moduleRoster = classData?.Roster;
        _playerSeat = classData?.PlayerSeat ?? -1;
        _clubs = classData?.Clubs ?? [];
        if (classData is null)
        {
            return;
        }

        foreach (int removedSeat in _actors.Keys.Where(
            seat => !classData.Roster.TryGetValue(seat, out var member) ||
                     _actors[seat].CharacterId != member.CharacterId).ToArray())
        {
            _actors.Remove(removedSeat);
            _mostPopularSeats.Remove(removedSeat);
            _newcomerSeats.Remove(removedSeat);
            foreach (var actor in _actors.Values)
            {
                actor.ClearContact(removedSeat);
            }

            foreach (var pair in _relationships.Keys.Where(
                pair => pair.OwnerSeat == removedSeat || pair.OtherSeat == removedSeat).ToArray())
            {
                _relationships.Remove(pair);
            }

            foreach (var recentActionKey in _recent.Keys.Where(
                recentActionKey => recentActionKey.Initiator == removedSeat || recentActionKey.Recipient == removedSeat).ToArray())
            {
                _recent.Remove(recentActionKey);
            }

            foreach (var dailyActionKey in _daily.Keys.Where(
                dailyActionKey => dailyActionKey.Initiator == removedSeat || dailyActionKey.Recipient == removedSeat).ToArray())
            {
                _daily.Remove(dailyActionKey);
            }
        }

        var seatsByCharacter = classData.Roster.ToDictionary(entry => entry.Value.CharacterId, entry => entry.Key);
        foreach (var (seat, member) in classData.Roster)
        {
            if (_actors.TryGetValue(seat, out var actor))
            {
                actor.Club = member.Club;
                actor.IsPlayer = seat == _playerSeat;
                continue;
            }
            var original = Original(seat);
            global::System.Collections.Generic.Dictionary<int, global::CampusSocialState.Actor> actorsBySeat = _actors;
            int newActorSeat = seat;
            global::CampusSocialState.Actor newActor = new Actor(seat, member, original, seatsByCharacter)
            {
                IsPlayer = seat == _playerSeat
            };
            actorsBySeat.Add(newActorSeat, newActor);
            if (newcomers && !_initialDay && !_newcomerSeats.Contains(seat))
            {
                _newcomerSeats.Add(seat);
            }
        }

        foreach (int ownerSeat in _actors.Keys)
        {
            foreach (int otherSeat in _actors.Keys)
            {
                var relationshipKey = (ownerSeat, otherSeat);
                if (ownerSeat == otherSeat || _relationships.ContainsKey(relationshipKey))
                {
                    continue;
                }

                RelationProgress? saved = null;
                if (Original(otherSeat) is not null && Original(ownerSeat) is { } original)
                {
                    original.Relationships.TryGetValue(classData.Roster[otherSeat].CharacterId, out saved);
                }

                var relation = new CampusSocialRelation(saved);
                _relationships.Add(relationshipKey, relation);
            }
        }

        MemberProgress? Original(int seat)
        {
            return classData.ProgressForSeat(seat);
        }
    }

    internal void RebindSavedCards(ClassData classData)
    {
        _moduleRoster = classData.Roster;
        foreach (var (seat, actor) in _actors)
        {
            actor.Card = classData.Roster[seat].NativeCard!;
        }

        _playerSeat = classData.PlayerSeat;
    }

    internal RosterMember WithUpdatedCard(int seat, RosterMember member)
    {
        return _actors.TryGetValue(seat, out var actor) && (actor.Trained || actor.EncounterCardChanged || actor.AauCardChanged)
            ? actor.WithUpdatedCard(member) : member;
    }

    private int CalculatePopularityTier(int seat)
    {
        int score = Popularity(seat);

        return score switch
        {
            <= 0 => 0,
            <= SocialLowRankMaximum => 1,
            <= SocialMiddleRankMaximum => 2,
            <= SocialHighRankMaximum => 3,
            <= SocialTopRankMaximum => 4,
            _ => 5
        };
    }

    // 0x56be90 sums incoming Love twice and Like once.
    private int Popularity(int seat)
    {
        return _actors.Keys.Where(
            ownerSeat => ownerSeat != seat).Sum(
                ownerSeat =>
        RelationshipCount(ownerSeat, seat, 0) * SocialLovePopularityWeight + RelationshipCount(ownerSeat, seat, 1));
    }

    private CampusSocialRules? GetRules()
    {
        if (!_loadedRules)
        {
            _loadedRules = true;
            _rules = CampusSocialRules.Load(
                _read,
                RefreshRelationshipOpinions,
                GetModules);
        }

        return _rules;
    }

    private AauModuleRuntime? GetModules()
    {
        return Modules;
    }

    internal static int Draw()
    {
        return CampusRandom.Draw();
    }

    internal static void Shuffle<T>(IList<T> items, Func<int> draw)
    {
        for (int index = 1; index < items.Count; index++)
        {
            int swapIndex = draw() % (index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }

    internal sealed partial class Actor
    {
        private const int ActorIntelligenceTierOffset = 0x68a;
        private const int ActorIntelligenceGradeOffset = 0x68b;
        private const int ActorIntelligenceValueOffset = 0x68c;
        private const int ActorStrengthTierOffset = 0x690;
        private const int ActorStrengthGradeOffset = 0x691;
        private const int ActorStrengthValueOffset = 0x692;
        private const int ActorClubGradeOffset = 0x696;
        private const int ActorClubValueOffset = 0x697;
        private const int ActorSociabilityOffset = 0x69b;
        private const int ActorVirtueOffset = 0x69d;
        private const int ActorOrientationOffset = 0x69e;
        private const int ActorTraitsOffset = 0x6a2;
        private const int ActorTraitCount = 39;
        private const int ActorValueMinimum = 100;
        private const int ActorValueMaximum = 999;
        private const int ActorTierZeroMaximum = 200;
        private const int ActorTierOneMaximum = 400;
        private const int ActorTierTwoMaximum = 600;
        private const int ActorTierThreeMaximum = 800;
        private const int ActorTierFourMaximum = 900;
        private const int ActorGradeWidth = 100;
        private const int ActorWeightedAbility = 4;
        private const int ActorClubWeightSum = 5;
        private const int ActorStrengthWeightedCategoryLimit = 5;
        private const int ActorIntelligenceWeightedCategoryLimit = 7;
        private const int ActorOpinionFirstOffset = 4;
        private const int ActorOpinionLastOffset = 0x55;
        private const int ActorOpinionOmittedOffset = 0x4f;
        private const int ActorApologyFlagsOffset = 0x45;
        private const int ActorApologyFlagCount = 10;
        private const int ActorGrievanceFlagThreshold = 3;
        private const int ActorConcernFlagsOffset = 0x50;
        private const int ActorConcernFlagCount = 6;
        private const int ActorConcernCounterOffset = 0x55;
        private const int ActorConcernInitialCounter = 2;
        private const int ActorUnfamiliarOpinionOffset = 0x0d;
        private const int ActorStrongDislikeOpinionOffset = 0x0e;
        private const int ActorModerateDislikeOpinionOffset = 0x0f;
        private const int ActorNoNegativeFeelingsOpinionOffset = 0x10;
        private const int ActorLoverLoveOpinionOffset = 0x14;
        private const int ActorLoverNeutralOpinionOffset = 0x15;
        private const int ActorLoverNegativeOpinionOffset = 0x16;
        private const int ActorModerateLoveOpinionOffset = 0x1c;
        private const int ActorModerateLikeOpinionOffset = 0x22;
        private const int ActorModerateHateOpinionOffset = 0x2f;
        private readonly Dictionary<int, byte[]>? _opinions;
        private readonly byte[]? _lovers;
        private readonly Dictionary<int, byte[]> _changedOpinions = new();
        private readonly byte[] _traits;
        private readonly HashSet<int> _clearedContacts = new();
        internal bool HasSavedSocialState => _opinions is not null;
        internal Guid CharacterId
        {
            get;
        }

        internal Actor(int seat, RosterMember member, MemberProgress? saved, Dictionary<Guid, int> seatsByCharacter)
        {
            Seat = seat;
            CharacterId = member.CharacterId;
            Card = member.NativeCard!;
            Gender = member.Gender;
            Personality = member.Personality;
            EncounterName = $"{member.Family} {member.Given}".Trim();
            Club = member.Club;
            int previewLength = RosterCard.PreviewLength(Card);
            var cardFields = Card.AsSpan(previewLength);
            // 0x537E80 writes these fields individually, omitting the in-memory padding bytes.
            Grades = [cardFields[ActorIntelligenceGradeOffset], cardFields[ActorStrengthGradeOffset], cardFields[ActorClubGradeOffset]];
            AbilityValues = [ReadInt(cardFields, ActorIntelligenceValueOffset), ReadInt(cardFields, ActorStrengthValueOffset), ReadInt(cardFields, ActorClubValueOffset)];
            Stamina = Math.Min(LoadStaminaLimit, StaminaCapacity());
            _abilityTiers = [cardFields[ActorIntelligenceTierOffset], cardFields[ActorStrengthTierOffset]];
            Sociability = cardFields[ActorSociabilityOffset];
            Virtue = cardFields[ActorVirtueOffset];
            Orientation = cardFields[ActorOrientationOffset];
            _traits = cardFields.Slice(ActorTraitsOffset, ActorTraitCount).ToArray();
            Mood = new CampusSocialMood(this, saved?.Mood);
            _opinions = saved is null ? null : RestoreOpinions(saved.Opinions, seatsByCharacter);
            _lovers = saved is null ? null : RestoreLovers(saved.Lovers, seatsByCharacter);
            Status = new CampusSocialStatus(saved?.Memory);
            InitializeOrdinaryRelationshipSlots(saved, seatsByCharacter);
        }

        internal int Seat
        {
            get;
        }
        internal bool IsPlayer
        {
            get; set;
        }
        internal byte[] Card
        {
            get; set;
        }
        internal int Gender
        {
            get;
        }
        internal int Personality
        {
            get; private set;
        }
        internal int Club
        {
            get; set;
        }
        internal int Orientation
        {
            get; private set;
        }
        internal int Sociability
        {
            get; private set;
        }
        internal int Virtue
        {
            get; private set;
        }
        internal int[] Grades
        {
            get;
        }
        internal int[] AbilityValues
        {
            get;
        }
        internal CampusSocialMood Mood
        {
            get;
        }
        internal CampusSocialStatus Status
        {
            get;
        }

        internal void RecordEvent(int historyType, int historyValue, params int[] seats)
        {
            Status.RecordEvent(historyType, historyValue, seats);
        }

        internal bool Trained
        {
            get; private set;
        }

        internal void Train(int intelligence, int strength, int clubCategory)
        {
            int trainedIntelligence = AbilityValues[0] + intelligence;
            AbilityValues[0] = Math.Clamp(trainedIntelligence, ActorValueMinimum, ActorValueMaximum);
            int trainedStrength = AbilityValues[1] + strength;
            AbilityValues[1] = Math.Clamp(trainedStrength, ActorValueMinimum, ActorValueMaximum);
            AbilityValues[2] = clubCategory switch
            {
                < ActorStrengthWeightedCategoryLimit => (AbilityValues[0] + ActorWeightedAbility * AbilityValues[1]) / ActorClubWeightSum,
                < ActorIntelligenceWeightedCategoryLimit => (ActorWeightedAbility * AbilityValues[0] + AbilityValues[1]) / ActorClubWeightSum,
                _ => (AbilityValues[0] + AbilityValues[1]) / 2,
            };
            for (int abilityIndex = 0; abilityIndex < Grades.Length; abilityIndex++)
            {
                int abilityGrade = AbilityValues[abilityIndex] / ActorGradeWidth - 1;
                Grades[abilityIndex] = Math.Max(0, abilityGrade);
            }
            _abilityTiers[(int)AauAbility.Intelligence] = AbilityTier(AbilityValues[(int)AauAbility.Intelligence]);
            _abilityTiers[(int)AauAbility.Strength] = AbilityTier(AbilityValues[(int)AauAbility.Strength]);

            Trained = true;
        }

        internal RosterMember WithUpdatedCard(RosterMember member)
        {
            var updated = (byte[])Card.Clone();
            int previewLength = RosterCard.PreviewLength(updated);
            var cardFields = updated.AsSpan(previewLength);
            if (Trained || AauCardChanged)
            {
                cardFields[ActorIntelligenceTierOffset] = (byte)_abilityTiers[(int)AauAbility.Intelligence];
                cardFields[ActorIntelligenceGradeOffset] = (byte)Grades[0];
                var intelligenceValueField = cardFields[ActorIntelligenceValueOffset..];
                BinaryPrimitives.WriteInt32LittleEndian(intelligenceValueField, AbilityValues[0]);
                cardFields[ActorStrengthTierOffset] = (byte)_abilityTiers[(int)AauAbility.Strength];
                cardFields[ActorStrengthGradeOffset] = (byte)Grades[1];
                var strengthValueField = cardFields[ActorStrengthValueOffset..];
                BinaryPrimitives.WriteInt32LittleEndian(strengthValueField, AbilityValues[1]);
                cardFields[ActorClubGradeOffset] = (byte)Grades[2];
                var clubValueField = cardFields[ActorClubValueOffset..];
                BinaryPrimitives.WriteInt32LittleEndian(clubValueField, AbilityValues[2]);
            }
            WriteEncounterCardFields(cardFields);

            return member with
            {
                NativeCard = updated
            };
        }

        private static byte AbilityTier(int abilityValue)
        {
            return abilityValue switch
            {
                <= ActorTierZeroMaximum => 0,
                <= ActorTierOneMaximum => 1,
                <= ActorTierTwoMaximum => 2,
                <= ActorTierThreeMaximum => 3,
                <= ActorTierFourMaximum => 4,
                _ => 5
            };
        }

        internal bool HasTrait(int traitIndex)
        {
            return (uint)traitIndex < _traits.Length && _traits[traitIndex] != 0;
        }

        internal bool HasLover(int targetSeat)
        {
            return (uint)targetSeat < GameSession.SeatCount &&
            (_romanceLovers.TryGetValue(targetSeat, out var loverEntry) ? loverEntry.Lover :
                _lovers is not null && !_clearedContacts.Contains(targetSeat) && _lovers[targetSeat * ConflictLoverRecordSize] != 0);
        }

        internal bool Opinion(int targetSeat, int opinionFieldOffset)
        {
            if (opinionFieldOffset is < ActorOpinionFirstOffset or > ActorOpinionLastOffset or ActorOpinionOmittedOffset)
            {
                return false;
            }

            if (OpinionEntry(targetSeat) is { } opinionBytes)
            {
                int serializedOpinionIndex = opinionFieldOffset < ActorOpinionOmittedOffset ? opinionFieldOffset : opinionFieldOffset - 1;

                return opinionBytes[serializedOpinionIndex] != 0;
            }

            return HasOpinion(targetSeat) && opinionFieldOffset is 0x0c or 0x0d;
        }

        private byte[]? OpinionEntry(int targetSeat)
        {
            return _changedOpinions.GetValueOrDefault(targetSeat) ??
            (_clearedContacts.Contains(targetSeat) ? null : _opinions?.GetValueOrDefault(targetSeat));
        }

        internal void ClearApologyFlags(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
            {
                return;
            }

            var changed = EditOpinion(targetSeat);
            changed.AsSpan(ActorApologyFlagsOffset, ActorApologyFlagCount).Clear();
            changed[6] = 0;
        }

        internal void RefreshRelationOpinion(int targetSeat, CampusSocialRelation relation)
        {
            bool unfamiliar = relation.TokenCount < FamiliarOpinionTokenMinimum;
            SetOpinion(targetSeat, ActorUnfamiliarOpinionOffset, unfamiliar);
            bool lover = HasLover(targetSeat);
            bool strongDislike = relation.Levels[2] == 0;
            bool moderateDislike = relation.Levels[2] == 1 && relation.Dominates(2);
            bool noNegativeFeelings = !lover && relation.Counts[2] == 0 && relation.Counts[3] == 0;
            bool loverLove = lover && relation.Levels[0] != 2 && relation.Dominates(0);
            bool loverNeutral = lover && relation.Levels[0] == 2 && relation.Levels[2] == 2 && relation.Levels[3] == 2;
            bool loverNegative = lover && (relation.Levels[2] != 2 || relation.Levels[3] != 2) && (relation.Dominates(2) || relation.Dominates(3));
            bool moderateLove = !lover && relation.Levels[0] == 1 && relation.Dominates(0);
            bool moderateLike = !lover && relation.Levels[1] == 1 && relation.Dominates(1);
            bool moderateHate = relation.Levels[3] == 1 && relation.Dominates(3);
            SetOpinion(targetSeat, ActorStrongDislikeOpinionOffset, strongDislike);
            SetOpinion(targetSeat, ActorModerateDislikeOpinionOffset, moderateDislike);
            SetOpinion(targetSeat, ActorNoNegativeFeelingsOpinionOffset, noNegativeFeelings);
            SetOpinion(targetSeat, ActorLoverLoveOpinionOffset, loverLove);
            SetOpinion(targetSeat, ActorLoverNeutralOpinionOffset, loverNeutral);
            SetOpinion(targetSeat, ActorLoverNegativeOpinionOffset, loverNegative);
            SetOpinion(targetSeat, ActorModerateLoveOpinionOffset, moderateLove);
            SetOpinion(targetSeat, ActorModerateLikeOpinionOffset, moderateLike);
            SetOpinion(targetSeat, ActorModerateHateOpinionOffset, moderateHate);
            int loveOpinionTargetSeat = targetSeat;
            bool loveNotStrong = relation.Levels[0] != 0;
            SetOpinion(loveOpinionTargetSeat, 0x42, loveNotStrong);
            if (Opinion(targetSeat, 0x43))
            {
                int neutralOpinionTargetSeat = targetSeat;
                bool neutralLoveAndLike = relation.Levels[0] == 2 && relation.Levels[1] == 2;
                SetOpinion(neutralOpinionTargetSeat, 0x44, neutralLoveAndLike);
            }

            int hateOpinionTargetSeat = targetSeat;
            bool strongHate = relation.Levels[3] == 0;
            SetOpinion(hateOpinionTargetSeat, 0x2e, strongHate);
            RefreshSpecialAttackOpinions(targetSeat);
        }

        internal void RefreshContactHistory(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
            {
                return;
            }

            int contactOpinionTargetSeat = targetSeat;
            bool noContactHistory = !Events(0).Any(
                contactEvent =>
                {
                    byte historySeat = (byte)targetSeat;

                    return contactEvent.Seats.Contains(historySeat);
                });
            SetOpinion(
                contactOpinionTargetSeat,
                0x0c,
                noContactHistory);
        }

        internal void RefreshGrievance(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
            {
                return;
            }

            int grievanceTargetSeat = targetSeat;
            bool hasGrievance = !HasTrait(35) && Enumerable.Range(ActorApologyFlagsOffset, ActorApologyFlagCount).Count(
                apologyFlagOffset => Opinion(targetSeat, apologyFlagOffset)) >= ActorGrievanceFlagThreshold;
            SetOpinion(
                grievanceTargetSeat,
                6,
                hasGrievance);
        }

        internal void RecordRomanticConcern(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
            {
                return;
            }

            if (!Opinion(targetSeat, 0x51))
            {
                SetOpinion(targetSeat, 0x51, true);
                var opinion = EditOpinion(targetSeat);
                var counterField = opinion.AsSpan(ActorConcernCounterOffset);
                BinaryPrimitives.WriteInt32LittleEndian(counterField, ActorConcernInitialCounter);
            }
            RefreshRomanticConcern(targetSeat);
        }

        internal void SetOpinion(int targetSeat, int opinionFieldOffset, bool enabled)
        {
            var existing = OpinionEntry(targetSeat);
            int serializedOpinionIndex = opinionFieldOffset < ActorOpinionOmittedOffset ? opinionFieldOffset : opinionFieldOffset - 1;
            byte previousFlag = existing is null ? opinionFieldOffset is 0x0c or 0x0d ? (byte)1 : (byte)0 : existing[serializedOpinionIndex];
            byte nextFlag = enabled ? (byte)1 : (byte)0;
            if (previousFlag != nextFlag)
            {
                EditOpinion(targetSeat)[serializedOpinionIndex] = nextFlag;
            }
        }

        private byte[] EditOpinion(int targetSeat)
        {
            if (!_changedOpinions.TryGetValue(targetSeat, out var changed))
            {
                changed = OpinionEntry(targetSeat) is { } opinionBytes ? (byte[])opinionBytes.Clone() : CreateInitialOpinion(targetSeat);
                _changedOpinions.Add(targetSeat, changed);
            }

            return changed;
        }

        internal bool HasOpinion(int targetSeat)
        {
            return _opinions is null || _clearedContacts.Contains(targetSeat) || _opinions.ContainsKey(targetSeat);
        }

        internal void ClearContact(int targetSeat)
        {
            _clearedContacts.Add(targetSeat);
            _changedOpinions[targetSeat] = CreateInitialOpinion(targetSeat);
            foreach (var opinion in _aauTransientOpinions.Keys.Where(opinion => opinion.Target == targetSeat).ToArray())
                _aauTransientOpinions.Remove(opinion);
            _ordinarySavedRelationshipSlots.Remove(targetSeat);
            SetRomanceLover(targetSeat, false);
            SetCompatibility(targetSeat, 0);
            _moodSources.RemoveWhere(
                moodSource => moodSource.SourceSeat == targetSeat);
            Status.ClearContact(targetSeat);
        }

        internal IEnumerable<CampusSocialEvent> Events(int historyType)
        {
            return Status.Events(historyType);
        }

        internal bool HasEvent(
            int historyType,
            int? historyValue,
            int? maxClass,
            int firstSeat = -1,
            int secondSeat = -1,
            int thirdSeat = -1)
        {
            return Events(historyType).Any(
                historyEvent => (historyValue is null || historyEvent.Payload == historyValue) &&
                (maxClass is null || historyEvent.Class <= maxClass) && historyEvent.Matches(firstSeat, secondSeat, thirdSeat));
        }

        private static int ReadInt(ReadOnlySpan<byte> bytes, int offset)
        {
            var intField = bytes[offset..];

            return BinaryPrimitives.ReadInt32LittleEndian(intField);
        }
    }
}
