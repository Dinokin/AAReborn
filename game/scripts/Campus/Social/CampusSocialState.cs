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
    private const int SocialDefaultMood = 8;
    private const int SocialDefaultOrdinalTrait = 2;
    private const int SocialLowRankMaximum = 60;
    private const int SocialMiddleRankMaximum = 200;
    private const int SocialHighRankMaximum = 600;
    private const int SocialTopRankMaximum = 800;
    private const int SocialLovePopularityWeight = 2;
    private const int FirstSoloTrainingAction = 108;
    private const int LastSoloTrainingAction = 110;
    private readonly Dictionary<int, Actor> _actors = new();
    private readonly Dictionary<(int Owner, int Other), CampusSocialRelation> _relationships = new();
    private readonly Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> _recent = new();
    private readonly Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> _daily = new();
    private readonly Func<string, string, byte[]?> _read;
    private CampusSocialRules? _rules;
    private bool _loadedRules;
    private int _playerSeat = -1;
    private IReadOnlyList<Club> _clubs = [];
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
        action is >= (int)CampusAction.Encourage and <= (int)CampusAction.GoHome or (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter;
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

        return response is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon && validSubject && CanAttempt(action, initiator, _playerSeat)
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
        var key = (initiatorSeat, recipientSeat, action);
        var prior = _recent.GetValueOrDefault(key);
        bool hadLunch = HasGroupCompletion(recipientSeat, (int)CampusAction.GroupHaveLunch);
        bool hadBreak = HasGroupCompletion(recipientSeat, (int)CampusAction.GroupTakeRest);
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
        int initiatorRank = Rank(initiatorSeat);
        var weekday = details?.Weekday ?? DayOfWeek.Monday;
        int cycleDay = details?.CycleDay ?? 1;
        int priorAttemptCount = (int)Math.Min(int.MaxValue, prior.Total);
        int recipientOutfit = SchoolDay?.Outfit(recipientSeat) ?? 0;
        bool recipientOutfitReady = SchoolDay?.Ready(recipientSeat) ?? true;
        bool highestLove = action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter && recipient.Virtue == 4 && IsHighestLove(recipientSeat, initiatorSeat);
        int score = rules.Score(
            action,
            initiator,
            recipient,
            towardInitiator,
            refusalCount,
            initiatorRank,
            HadAcceptedTalk,
            invitationRow,
            hadLunch,
            hadBreak,
            aboutSeat,
            recipientTowardSubject,
            period,
            weekday,
            cycleDay,
            priorAttemptCount,
            recipientOutfit,
            recipientOutfitReady,
            highestLove);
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

        int row = RelationshipRow();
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
            row,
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

        return outcome;

        bool RepeatedRefusal()
        {
            uint attempts = _recent.GetValueOrDefault(key).Total;

            return response == (int)CampusResponse.Refused && action != (int)CampusAction.Grumble && unchecked(attempts + 1) >= RepeatedAttemptBoundary;
        }

        bool HasUnlovedInvitation(int other)
        {
            var invitationKey = (recipientSeat, other);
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

            return CampusSocialRules.EffectRow(
                action,
                response,
                repeated,
                towardInitiator,
                hadLunch,
                campusTime);
        }

        void Relationship(bool initiatorOwns)
        {
            var owner = initiatorOwns ? initiator : recipient;
            var other = initiatorOwns ? recipient : initiator;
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
                    owner,
                    other,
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
                    owner,
                    other,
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
                recipient.RecordEvent(69, 0, initiatorSeat);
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
            else
            {
                effectRow = CampusSocialRules.EffectRow(
                    action,
                    response,
                    false,
                    towardInitiator,
                    hadLunch,
                    campusTime);
            }

            var owner = initiatorOwns ? initiator : recipient;
            var other = initiatorOwns ? recipient : initiator;
            var relation = initiatorOwns ? towardRecipient : towardInitiator;
            var toSubject = initiatorOwns ? initiatorTowardSubject : recipientTowardSubject;
            int block = initiatorOwns ? InitiatorMoodBlock : RecipientMoodBlock;
            bool appliedMood = false;
            if (effectRow >= 0)
            {
                appliedMood = rules.ApplyMood(
                    effectRow,
                    block,
                    owner,
                    draw,
                    other);
            }

            if (!appliedMood && subject is not null)
            {
                rules.ApplyAboutMood(
                    action,
                    response,
                    initiatorOwns,
                    aboutIsInitiator,
                    owner,
                    other,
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
                recipient.RecordEvent(71, 1, initiatorSeat);
            }

            if (subject is not null)
            {
                int eventType = action switch
                {
                    (int)CampusAction.SpreadGoodRumor => 59,
                    (int)CampusAction.GetAlongWithSomeone => 62,
                    (int)CampusAction.WantToGetAlongWithSomeone => 61,
                    (int)CampusAction.SpreadBadRumor => 60,
                    _ => 63
                };
                initiator.RecordEvent(
                    eventType,
                    response,
                    initiatorSeat,
                    recipientSeat,
                    subject.Seat);
                recipient.RecordEvent(
                    eventType,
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
                int eventType = action == (int)CampusAction.GoToClass ? 32 : 33;
                initiator.RecordEvent(
                    eventType,
                    0,
                    initiatorSeat,
                    recipientSeat);
                recipient.RecordEvent(
                    eventType,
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

    internal int Mood(int seat)
    {
        return _actors.TryGetValue(seat, out var actor) ? actor.Mood.Mode : SocialDefaultMood;
    }

    internal int SocialRank(int seat)
    {
        return Rank(seat);
    }

    internal int? LeadingRelationshipAxis(int owner, int other)
    {
        var key = (owner, other);

        return _relationships.TryGetValue(key, out var relation) ? relation.LeadingAxis : null;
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

    internal int Grade(int seat, int kind)
    {
        return _actors.TryGetValue(seat, out var actor) && (uint)kind < OrdinaryAbilityCount
        ? actor.Grades[kind] : 0;
    }

    internal int StaminaCapacity(int seat)
    {
        if (!_actors.TryGetValue(seat, out var actor))

            return 0;

        int average = (actor.Values[0] + actor.Values[1]) / 2;

        return Math.Max(0, average);
    }

    internal bool HasTrait(int seat, int nativeIndex)
    {
        return _actors.TryGetValue(seat, out var actor) && actor.HasTrait(nativeIndex);
    }

    internal int RelationshipLevel(int ownerSeat, int otherSeat, int axis)
    {
        var key = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(key, out var relationship) && (uint)axis < OrdinaryRelationshipAxisCount
            ? relationship.Levels[axis] : OrdinaryNeutralLevel;
    }

    internal int RelationshipCount(int ownerSeat, int otherSeat, int axis)
    {
        var key = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(key, out var relationship) && (uint)axis < OrdinaryRelationshipAxisCount
            ? relationship.Counts[axis] : 0;
    }

    internal bool HasRecentAction(int actorSeat, int recipientSeat, int action)
    {
        var key = (actorSeat, recipientSeat, action);

        return _recent.ContainsKey(key);
    }

    internal int RecentRefusals(int actorSeat, int recipientSeat, int action)
    {
        var key = (actorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(key).Refusals;
    }

    internal int RecentAcceptances(int actorSeat, int recipientSeat, int action)
    {
        var key = (actorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(key).Acceptances;
    }

    internal int RecentAttempts(int initiatorSeat, int recipientSeat, int action)
    {
        var key = (initiatorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(key).Total;
    }

    internal CampusActionRecord StoredConversation(
        int owner,
        int other,
        int action,
        bool sent)
    {
        return _actors.TryGetValue(owner, out var actor) ? actor.Status.Action(other, action, sent) : default;
    }

    internal CampusHomeStudyTargetState HomeStudyTargetState(int owner, int other)
    {
        if (!_actors.TryGetValue(owner, out var actor))
        {
            return default;
        }

        int daysLovers = actor.DaysLovers(other);
        int pairCount = actor.Status.PairEncounterCount(other);
        int compatibility = actor.CompatibilityWith(other);
        bool hasAgreement = actor.Status.EncounterAgreement(0, other) is not null ||
            actor.Status.EncounterAgreement(1, other) is not null;

        return new(
            daysLovers,
            pairCount,
            compatibility,
            hasAgreement);
    }

    internal bool HasDailyAcceptedSent(int owner, int action)
    {
        return _daily.Any(
            entry => entry.Key.Initiator == owner && entry.Key.Action == action && entry.Value.Acceptances != 0);
    }

    internal bool HasDailyReceived(
        int owner,
        int action,
        int? sender = null,
        bool acceptedOnly = false)
    {
        return _daily.Any(
            entry => entry.Key.Recipient == owner && entry.Key.Action == action &&
            (sender is null || entry.Key.Initiator == sender) && (!acceptedOnly || entry.Value.Acceptances != 0));
    }

    internal bool HasDailyAcceptedReceived(int owner, int action)
    {
        return HasDailyReceived(owner, action, acceptedOnly: true);
    }

    internal bool HasStatusSeatFlag(int owner, int seat)
    {
        return _actors.TryGetValue(owner, out var actor) && actor.Status.HasSeatFlag(seat);
    }

    internal bool HasLover(int owner, int other)
    {
        return _actors.TryGetValue(owner, out var actor) && actor.HasLover(other);
    }

    internal bool HasOtherLover(int owner, int other)
    {
        return _actors.TryGetValue(owner, out var actor) && Enumerable.Range(0, ClassSaves.SeatCount).Any(
            seat => seat != other && actor.HasLover(seat));
    }

    internal IEnumerable<CampusSocialEvent> History(int owner, int type)
    {
        return _actors.TryGetValue(owner, out var actor) ? actor.Events(type) : [];
    }

    internal bool HasHistoryEvent(
        int owner,
        int type,
        int? value,
        int? maxClass,
        params int[] seats)
    {
        return History(owner, type).Any(
            entry => (value is null || entry.Value == value) &&
            (maxClass is null || entry.Class <= maxClass) && seats.Select(
                (seat, index) => (seat, index)).All(
                    pair =>
                pair.seat < 0 || pair.index < entry.Seats.Length && entry.Seats[pair.index] == pair.seat));
    }

    internal bool HasHistorySeat(
        int owner,
        int type,
        int maxClass,
        int seat)
    {
        return History(owner, type).Any(
            entry =>
            {
                if (entry.Class > maxClass)

                    return false;

                byte historySeat = (byte)seat;

                return entry.Seats.Contains(historySeat);
            });
    }

    internal bool HasOpinionFlag(int ownerSeat, int otherSeat, int nativeByteOffset)
    {
        return _actors.TryGetValue(ownerSeat, out var owner) && owner.Opinion(otherSeat, nativeByteOffset);
    }

    internal bool HasApologyCause(int actorSeat, int targetSeat)
    {
        if (!_actors.TryGetValue(actorSeat, out var actor) || !_actors.TryGetValue(targetSeat, out var target))
        {
            return false;
        }

        if (target.Opinion(actorSeat, 6) || actor.HasEvent(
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
            actor.HasLover(targetSeat) && target.Events(7).Any(
                entry =>
                {
                    if (entry.Class >= DayHistoryClass)

                        return false;

                    byte historySeat = (byte)actorSeat;

                    return entry.Seats.Contains(historySeat);
                }))
        {
            return true;
        }

        // Target predicates 12 and 360 each gate Apologize in the original action matrix.
        var lunchEvents = actor.Events(24);
        var restEvents = actor.Events(26);
        var events = lunchEvents.Concat(restEvents);
        bool row12 = events.Any(
            entry => entry.Class < 2 &&
            (entry.Value == 0 && entry.Matches(-1, targetSeat) || entry.Value == 1 && entry.Matches(targetSeat)));
        bool row360 = events.Any(
            entry => entry.Class < 3 && entry.Value != targetSeat && entry.Value != -1 &&
            (entry.Matches(targetSeat) || entry.Matches(-1, targetSeat)));

        return row12 && row360;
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
                bool exempt = actor.HasTrait(PregnancyExemptTrait);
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
        if (action is < FirstSoloTrainingAction or > LastSoloTrainingAction || seat == ClassSaves.TeacherSeat ||
            seat == _playerSeat && !CampusSocialRules.AdditionalFlag("pc_auto_mode") ||
            !_actors.TryGetValue(seat, out var actor) || GetRules() is not { } rules)
        {
            return null;
        }

        int category = (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;

        global::CampusSocialRules receiverRules = rules;
        int computedKind = action - FirstSoloTrainingAction;

        return receiverRules.CompleteTraining(
            computedKind,
            category,
            actor,
            draw);
    }

    internal void Load(ClassData? data)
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
        LoadDayState(data);
        SyncRoster(data);
    }

    internal void SyncRoster(ClassData? data, bool newcomers = false)
    {
        _playerSeat = data?.PlayerSeat ?? -1;
        _clubs = data?.Clubs ?? [];
        if (data is null)
        {
            return;
        }

        foreach (int seat in _actors.Keys.Where(
            seat => !data.Roster.TryGetValue(seat, out var member) ||
                     !ReferenceEquals(_actors[seat].Card, member.NativeCard)).ToArray())
        {
            _actors.Remove(seat);
            _mostPopularSeats.Remove(seat);
            _newcomerSeats.Remove(seat);
            foreach (var actor in _actors.Values)
            {
                actor.ClearContact(seat);
            }

            foreach (var pair in _relationships.Keys.Where(
                pair => pair.Owner == seat || pair.Other == seat).ToArray())
            {
                _relationships.Remove(pair);
            }

            foreach (var key in _recent.Keys.Where(
                key => key.Initiator == seat || key.Recipient == seat).ToArray())
            {
                _recent.Remove(key);
            }

            foreach (var key in _daily.Keys.Where(
                key => key.Initiator == seat || key.Recipient == seat).ToArray())
            {
                _daily.Remove(key);
            }
        }

        foreach (var (seat, member) in data.Roster)
        {
            if (_actors.TryGetValue(seat, out var actor))
            {
                actor.Club = member.Club;
                actor.IsPlayer = seat == _playerSeat;
                continue;
            }
            var original = Original(seat);
            global::System.Collections.Generic.Dictionary<int, global::CampusSocialState.Actor> receiverActors = _actors;
            int computedKey = seat;
            global::CampusSocialState.Actor computedValue = new Actor(seat, member, original)
            {
                IsPlayer = seat == _playerSeat
            };
            receiverActors.Add(computedKey, computedValue);
            if (newcomers && !_initialDay && !_newcomerSeats.Contains(seat))
            {
                _newcomerSeats.Add(seat);
            }
        }

        foreach (int owner in _actors.Keys)
        {
            foreach (int other in _actors.Keys)
            {
                var relationshipKey = (owner, other);
                if (owner == other || _relationships.ContainsKey(relationshipKey))
                {
                    continue;
                }

                byte[]? saved = null;
                if (Original(other) is not null && Original(owner) is { } original)
                {
                    original.Relationships.TryGetValue(other, out saved);
                }

                var relation = new CampusSocialRelation(saved);
                _relationships.Add(relationshipKey, relation);
            }
        }

        NativeMemberState? Original(int seat)
        {
            return data.NativeState is { } state &&
            state.Members.TryGetValue(seat, out var member) && data.RetainsMember(seat, member) ? member : null;
        }
    }

    internal bool WriteMood(BinaryWriter writer, int seat, byte[]? existing)
    {
        if (!_actors.TryGetValue(seat, out var actor) || existing is not null && !actor.Mood.Changed)
        {
            return false;
        }

        actor.Mood.Write(writer);

        return true;
    }

    internal bool WriteRelationship(BinaryWriter writer, int seat, int target)
    {
        var key = (seat, target);
        if (!_relationships.TryGetValue(key, out var relationship) || !relationship.Changed)
        {
            return false;
        }

        relationship.Write(writer, target);

        return true;
    }

    internal bool HasRelationshipChanges(int seat, int target)
    {
        var key = (seat, target);

        return _relationships.TryGetValue(key, out var relationship) && relationship.Changed;
    }

    internal bool WriteStatus(
        BinaryWriter writer,
        int seat,
        NativeMemberState? original,
        int version)
    {
        if (!_actors.TryGetValue(seat, out var actor) || !actor.Status.Changed)
        {
            return false;
        }

        actor.Status.Write(writer, original, version);

        return true;
    }

    internal byte[]? UpdatedOpinion(int owner, int target)
    {
        return _actors.TryGetValue(owner, out var actor) ? actor.UpdatedOpinion(target) : null;
    }

    internal void RebindSavedCards(ClassData data)
    {
        foreach (var (seat, actor) in _actors)
        {
            actor.Card = data.Roster[seat].NativeCard!;
        }

        _playerSeat = data.PlayerSeat;
    }

    internal RosterMember WithUpdatedCard(int seat, RosterMember member)
    {
        return _actors.TryGetValue(seat, out var actor) && (actor.Trained || actor.EncounterCardChanged)
            ? actor.WithUpdatedCard(member) : member;
    }

    private int Rank(int seat)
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
            owner => owner != seat).Sum(
                owner =>
        RelationshipCount(owner, seat, 0) * SocialLovePopularityWeight + RelationshipCount(owner, seat, 1));
    }

    private CampusSocialRules? GetRules()
    {
        if (!_loadedRules)
        {
            _loadedRules = true;
            _rules = CampusSocialRules.Load(
                _read,
                RefreshRelationshipOpinions);
        }

        return _rules;
    }

    internal static int Draw()
    {
        return CampusRandom.Draw();
    }

    internal static void Shuffle<T>(IList<T> items, Func<int> draw)
    {
        for (int index = 1; index < items.Count; index++)
        {
            int other = draw() % (index + 1);
            (items[index], items[other]) = (items[other], items[index]);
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

        internal Actor(int seat, RosterMember member, NativeMemberState? saved)
        {
            Seat = seat;
            Card = member.NativeCard!;
            Gender = member.Gender;
            EncounterName = $"{member.Family} {member.Given}".Trim();
            Club = member.Club;
            int previewLength = RosterCard.PreviewLength(Card);
            var fields = Card.AsSpan(previewLength);
            // 0x537E80 writes these fields individually, omitting the in-memory padding bytes.
            Grades = [fields[ActorIntelligenceGradeOffset], fields[ActorStrengthGradeOffset], fields[ActorClubGradeOffset]];
            Values = [ReadInt(fields, ActorIntelligenceValueOffset), ReadInt(fields, ActorStrengthValueOffset), ReadInt(fields, ActorClubValueOffset)];
            Sociability = fields[ActorSociabilityOffset];
            Virtue = fields[ActorVirtueOffset];
            Orientation = fields[ActorOrientationOffset];
            _traits = fields.Slice(ActorTraitsOffset, ActorTraitCount).ToArray();
            Mood = new CampusSocialMood(this, saved?.Mood);
            _opinions = saved?.Opinions;
            _lovers = saved?.Lovers;
            Status = new CampusSocialStatus(saved);
            InitializeOrdinaryRelationshipSlots(saved);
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
        internal int Club
        {
            get; set;
        }
        internal int Orientation
        {
            get;
        }
        internal int Sociability
        {
            get;
        }
        internal int Virtue
        {
            get;
        }
        internal int[] Grades
        {
            get;
        }
        internal int[] Values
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

        internal void RecordEvent(int type, int value, params int[] seats)
        {
            Status.RecordEvent(type, value, seats);
        }

        internal bool Trained
        {
            get; private set;
        }

        internal void Train(int intelligence, int strength, int category)
        {
            int trainedIntelligence = Values[0] + intelligence;
            Values[0] = Math.Clamp(trainedIntelligence, ActorValueMinimum, ActorValueMaximum);
            int trainedStrength = Values[1] + strength;
            Values[1] = Math.Clamp(trainedStrength, ActorValueMinimum, ActorValueMaximum);
            Values[2] = category switch
            {
                < ActorStrengthWeightedCategoryLimit => (Values[0] + ActorWeightedAbility * Values[1]) / ActorClubWeightSum,
                < ActorIntelligenceWeightedCategoryLimit => (ActorWeightedAbility * Values[0] + Values[1]) / ActorClubWeightSum,
                _ => (Values[0] + Values[1]) / 2,
            };
            for (int index = 0; index < Grades.Length; index++)
            {
                int grade = Values[index] / ActorGradeWidth - 1;
                Grades[index] = Math.Max(0, grade);
            }

            Trained = true;
        }

        internal RosterMember WithUpdatedCard(RosterMember member)
        {
            var updated = (byte[])Card.Clone();
            int previewLength = RosterCard.PreviewLength(updated);
            var fields = updated.AsSpan(previewLength);
            if (Trained)
            {
                fields[ActorIntelligenceTierOffset] = Tier(Values[0]);
                fields[ActorIntelligenceGradeOffset] = (byte)Grades[0];
                var valueField0 = fields[ActorIntelligenceValueOffset..];
                BinaryPrimitives.WriteInt32LittleEndian(valueField0, Values[0]);
                fields[ActorStrengthTierOffset] = Tier(Values[1]);
                fields[ActorStrengthGradeOffset] = (byte)Grades[1];
                var valueField1 = fields[ActorStrengthValueOffset..];
                BinaryPrimitives.WriteInt32LittleEndian(valueField1, Values[1]);
                fields[ActorClubGradeOffset] = (byte)Grades[2];
                var valueField2 = fields[ActorClubValueOffset..];
                BinaryPrimitives.WriteInt32LittleEndian(valueField2, Values[2]);
            }
            WriteEncounterCardFields(fields);

            return member with
            {
                NativeCard = updated
            };

            static byte Tier(int value)
            {
                return value switch
                {
                    <= ActorTierZeroMaximum => 0,
                    <= ActorTierOneMaximum => 1,
                    <= ActorTierTwoMaximum => 2,
                    <= ActorTierThreeMaximum => 3,
                    <= ActorTierFourMaximum => 4,
                    _ => 5
                };
            }
        }

        internal bool HasTrait(int index)
        {
            return (uint)index < _traits.Length && _traits[index] != 0;
        }

        internal bool HasLover(int target)
        {
            return (uint)target < ClassSaves.SeatCount &&
            (_romanceLovers.TryGetValue(target, out var entry) ? entry.Lover :
                _lovers is not null && !_clearedContacts.Contains(target) && _lovers[target * ConflictLoverRecordSize] != 0);
        }

        internal bool Opinion(int target, int field)
        {
            if (field is < ActorOpinionFirstOffset or > ActorOpinionLastOffset or ActorOpinionOmittedOffset)
            {
                return false;
            }

            if (OpinionEntry(target) is { } entry)
            {
                int index = field < ActorOpinionOmittedOffset ? field : field - 1;

                return entry[index] != 0;
            }

            return HasOpinion(target) && field is 0x0c or 0x0d;
        }

        private byte[]? OpinionEntry(int target)
        {
            return _changedOpinions.GetValueOrDefault(target) ??
            (_clearedContacts.Contains(target) ? null : _opinions?.GetValueOrDefault(target));
        }

        internal byte[]? UpdatedOpinion(int target)
        {
            return _changedOpinions.GetValueOrDefault(target);
        }

        internal void ClearApologyFlags(int target)
        {
            if (!HasOpinion(target))
            {
                return;
            }

            var changed = EditOpinion(target);
            changed.AsSpan(ActorApologyFlagsOffset, ActorApologyFlagCount).Clear();
            changed[6] = 0;
        }

        internal void RefreshRelationOpinion(int target, CampusSocialRelation relation)
        {
            bool unfamiliar = relation.TokenCount < FamiliarOpinionTokenMinimum;
            SetOpinion(target, ActorUnfamiliarOpinionOffset, unfamiliar);
            bool lover = HasLover(target);
            bool strongDislike = relation.Levels[2] == 0;
            bool moderateDislike = relation.Levels[2] == 1 && relation.Dominates(2);
            bool noNegativeFeelings = !lover && relation.Counts[2] == 0 && relation.Counts[3] == 0;
            bool loverLove = lover && relation.Levels[0] != 2 && relation.Dominates(0);
            bool loverNeutral = lover && relation.Levels[0] == 2 && relation.Levels[2] == 2 && relation.Levels[3] == 2;
            bool loverNegative = lover && (relation.Levels[2] != 2 || relation.Levels[3] != 2) && (relation.Dominates(2) || relation.Dominates(3));
            bool moderateLove = !lover && relation.Levels[0] == 1 && relation.Dominates(0);
            bool moderateLike = !lover && relation.Levels[1] == 1 && relation.Dominates(1);
            bool moderateHate = relation.Levels[3] == 1 && relation.Dominates(3);
            SetOpinion(target, ActorStrongDislikeOpinionOffset, strongDislike);
            SetOpinion(target, ActorModerateDislikeOpinionOffset, moderateDislike);
            SetOpinion(target, ActorNoNegativeFeelingsOpinionOffset, noNegativeFeelings);
            SetOpinion(target, ActorLoverLoveOpinionOffset, loverLove);
            SetOpinion(target, ActorLoverNeutralOpinionOffset, loverNeutral);
            SetOpinion(target, ActorLoverNegativeOpinionOffset, loverNegative);
            SetOpinion(target, ActorModerateLoveOpinionOffset, moderateLove);
            SetOpinion(target, ActorModerateLikeOpinionOffset, moderateLike);
            SetOpinion(target, ActorModerateHateOpinionOffset, moderateHate);
            int computedTarget = target;
            bool computedValue2 = relation.Levels[0] != 0;
            SetOpinion(computedTarget, 0x42, computedValue2);
            if (Opinion(target, 0x43))
            {
                int computedTarget2 = target;
                bool computedValue3 = relation.Levels[0] == 2 && relation.Levels[1] == 2;
                SetOpinion(computedTarget2, 0x44, computedValue3);
            }

            int computedTarget3 = target;
            bool computedValue4 = relation.Levels[3] == 0;
            SetOpinion(computedTarget3, 0x2e, computedValue4);
            RefreshSpecialAttackOpinions(target);
        }

        internal void RefreshContactHistory(int target)
        {
            if (!HasOpinion(target))
            {
                return;
            }

            int computedTarget4 = target;
            bool computedValue5 = !Events(0).Any(
                entry =>
                {
                    byte historySeat = (byte)target;

                    return entry.Seats.Contains(historySeat);
                });
            SetOpinion(
                computedTarget4,
                0x0c,
                computedValue5);
        }

        internal void RefreshGrievance(int target)
        {
            if (!HasOpinion(target))
            {
                return;
            }

            int computedTarget5 = target;
            bool computedValue6 = !HasTrait(35) && Enumerable.Range(ActorApologyFlagsOffset, ActorApologyFlagCount).Count(
                field => Opinion(target, field)) >= ActorGrievanceFlagThreshold;
            SetOpinion(
                computedTarget5,
                6,
                computedValue6);
        }

        internal void RecordRomanticConcern(int target)
        {
            if (!HasOpinion(target))
            {
                return;
            }

            if (!Opinion(target, 0x51))
            {
                SetOpinion(target, 0x51, true);
                var opinion = EditOpinion(target);
                var counterField = opinion.AsSpan(ActorConcernCounterOffset);
                BinaryPrimitives.WriteInt32LittleEndian(counterField, ActorConcernInitialCounter);
            }
            RefreshRomanticConcern(target);
        }

        internal void SetOpinion(int target, int field, bool value)
        {
            var existing = OpinionEntry(target);
            int index = field < ActorOpinionOmittedOffset ? field : field - 1;
            byte previous = existing is null ? field is 0x0c or 0x0d ? (byte)1 : (byte)0 : existing[index];
            byte next = value ? (byte)1 : (byte)0;
            if (previous != next)
            {
                EditOpinion(target)[index] = next;
            }
        }

        private byte[] EditOpinion(int target)
        {
            if (!_changedOpinions.TryGetValue(target, out var changed))
            {
                changed = OpinionEntry(target) is { } entry ? (byte[])entry.Clone() : ClassSaveFile.InitialOpinion(target);
                _changedOpinions.Add(target, changed);
            }

            return changed;
        }

        internal bool HasOpinion(int target)
        {
            return _opinions is null || _clearedContacts.Contains(target) || _opinions.ContainsKey(target);
        }

        internal void ClearContact(int target)
        {
            _clearedContacts.Add(target);
            _changedOpinions[target] = ClassSaveFile.InitialOpinion(target);
            _ordinarySavedRelationshipSlots.Remove(target);
            SetRomanceLover(target, false);
            SetCompatibility(target, 0);
            _moodSources.RemoveWhere(
                source => source.OtherSeat == target);
            Status.ClearContact(target);
        }

        internal IEnumerable<CampusSocialEvent> Events(int type)
        {
            return Status.Events(type);
        }

        internal bool HasEvent(
            int type,
            int? value,
            int? maxClass,
            int first = -1,
            int second = -1,
            int third = -1)
        {
            return Events(type).Any(
                entry => (value is null || entry.Value == value) &&
                (maxClass is null || entry.Class <= maxClass) && entry.Matches(first, second, third));
        }

        private static int ReadInt(ReadOnlySpan<byte> bytes, int offset)
        {
            var field = bytes[offset..];

            return BinaryPrimitives.ReadInt32LittleEndian(field);
        }
    }
}
