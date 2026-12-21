using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal enum CampusAbility
{
    Intelligence = 0,
    Strength = 1,
    Club = 2
}

internal sealed record CampusSocialOutcome(int Action, int InitiatorSeat, int RecipientSeat, int Response, int Score, int EffectRow, int? AboutSeat = null)
{
    internal CampusEncounterReplyFlags ReplyFlags { get; set; }

    internal CampusModuleEncounterRoute? ModuleRoute { get; set; }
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
    private readonly Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> _daily = new();
    private readonly Func<string, string, byte[]?> _read;
    private readonly Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> _recent = new();
    private readonly Dictionary<(int OwnerSeat, int OtherSeat), CampusSocialRelation> _relationships = new();
    private IReadOnlyList<Club> _clubs = [];
    private bool _loadedRules;
    private AauModuleSession? _modules;
    private int _playerSeat = -1;
    private CampusSocialRules? _rules;

    internal CampusSocialState(Func<string, string, byte[]?>? read = null)
    {
        _read = read ?? ((pack, member) => Assets.Instance.ReadMember(pack, member));
    }

    internal AauModuleSession? Modules
    {
        get => _modules;
        set
        {
            _modules = value;

            if (_rules is not null)
                _rules.Modules = value;
        }
    }

    internal CampusSchoolDay? SchoolDay { get; set; }

    internal bool CanAttempt(int action, int initiatorSeat, int recipientSeat) => (initiatorSeat != _playerSeat || GameSession.EffectiveAutoPlayer) && (recipientSeat != _playerSeat || GameSession.EffectiveAutoPlayer || CanApproachPlayer(action)) && CanConverse(action, initiatorSeat, recipientSeat);

    private bool CanConverse(int action, int initiatorSeat, int recipientSeat) => CampusSocialRules.Supports(action) && initiatorSeat != recipientSeat && _actors.ContainsKey(initiatorSeat) && _actors.ContainsKey(recipientSeat) && (action != (int)CampusAction.SpreadBadRumor || !CampusSocialRules.AdditionalFlag("disable_insults_and_rumors")) && GetRules()?.SupportsActiveCoefficients(action) == true;

    internal bool CanAttemptAbout(int action, int initiatorSeat, int recipientSeat, int aboutSeat) => action is >= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove && CanDiscuss(action, initiatorSeat, recipientSeat, aboutSeat) && CanAttempt(action, initiatorSeat, recipientSeat);

    private bool CanDiscuss(int action, int initiator, int recipient, int subject) => (action == (int)CampusAction.AskAboutLove || subject != initiator) && subject != recipient && _actors.ContainsKey(subject);

    internal bool CanPlayerConverse(int action, int recipient, int? subject) => CanConverse(action, _playerSeat, recipient) && (action is >= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove ? subject is { } seat && CanDiscuss(action, _playerSeat, recipient, seat) : subject is null);

    internal CampusSocialOutcome? ResolvePlayerConversation(int action, int recipient, int? subject, ClassData? details = null, CampusPeriod period = CampusPeriod.Home, Action<CampusSocialOutcome>? beforeEffects = null)
    {
        if (!CanPlayerConverse(action, recipient, subject))
            return null;

        return ResolvePair(action, _playerSeat, recipient, subject, null, beforeEffects, details: details, period: period);
    }

    internal void RecordConversationContact(int initiator, int recipient)
    {
        Actor sender = _actors[initiator];
        Actor receiver = _actors[recipient];
        RecordPublicPairContact(sender, receiver);
        sender.RefreshContactHistory(recipient);
        receiver.RefreshContactHistory(initiator);
    }

    private static bool CanApproachPlayer(int action) => !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action") && action is >= (int)CampusAction.Encourage and <= (int)CampusAction.GoHome or (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.SpecialDoorEncounter;

    internal CampusSocialOutcome? ResolveIncomingConversation(int action, int initiator, int? subject, int response, ClassData? details = null, CampusPeriod period = CampusPeriod.Home)
    {
        bool validSubject = action is >= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove ? subject is { } seat && CanDiscuss(action, initiator, _playerSeat, seat) : subject is null;

        if (response is not (>= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon) || !validSubject)
            return null;

        bool canAttempt = action == (int)CampusAction.SpecialDoorEncounter ? initiator != _playerSeat && CanApproachPlayer(action) && _actors.ContainsKey(initiator) && _actors.ContainsKey(_playerSeat) && GetRules() is not null : CanAttempt(action, initiator, _playerSeat);

        return canAttempt ? ResolvePair(action, initiator, _playerSeat, subject, null, null, response, details, period) : null;
    }

    internal CampusSocialOutcome? ResolveAbout(int action, int initiatorSeat, int recipientSeat, int aboutSeat, Func<int> draw, Action<CampusSocialOutcome>? beforeEffects = null) => CanAttemptAbout(action, initiatorSeat, recipientSeat, aboutSeat) ? ResolvePair(action, initiatorSeat, recipientSeat, aboutSeat, draw, beforeEffects) : null;

    internal CampusSocialOutcome? ResolveNpcConversation(int action, int initiatorSeat, int recipientSeat, ClassData details, CampusPeriod period, Func<int> draw, Action<CampusSocialOutcome> beforeEffects) => action is not (>= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove) && CanAttempt(action, initiatorSeat, recipientSeat) ? ResolvePair(action, initiatorSeat, recipientSeat, null, draw, beforeEffects, details: details, period: period) : null;

    private CampusSocialOutcome? ResolvePair(int action, int initiatorSeat, int recipientSeat, int? aboutSeat, Func<int>? draw, Action<CampusSocialOutcome>? beforeEffects, int? playerResponse = null, ClassData? details = null, CampusPeriod period = CampusPeriod.Home)
    {
        if (_rules is not { } rules)
            return null;

        draw ??= CampusRandom.Draw;
        Actor initiator = _actors[initiatorSeat];
        Actor recipient = _actors[recipientSeat];

        if (!initiator.IsPlayer && !recipient.IsPlayer)
            RecordPublicPairContact(initiator, recipient);

        CampusSocialRelation towardInitiator = _relationships[(recipientSeat, initiatorSeat)];
        CampusSocialRelation towardRecipient = _relationships[(initiatorSeat, recipientSeat)];
        Actor? subject = aboutSeat is { } subjectSeat ? _actors[subjectSeat] : null;
        CampusSocialRelation? recipientTowardSubject = null;

        if (subject is not null)
        {
            (int recipientSeat, int Seat) subjectKey = (recipientSeat, subject.Seat);
            recipientTowardSubject = _relationships.GetValueOrDefault(subjectKey);
        }

        CampusSocialRelation? initiatorTowardSubject = null;

        if (subject is not null)
        {
            (int initiatorSeat, int Seat) subjectKey = (initiatorSeat, subject.Seat);
            initiatorTowardSubject = _relationships.GetValueOrDefault(subjectKey);
        }

        bool aboutIsInitiator = subject == initiator;
        (int initiatorSeat, int recipientSeat, int action) attemptKey = (initiatorSeat, recipientSeat, action);
        CampusActionRecord prior = _recent.GetValueOrDefault(attemptKey);
        bool recipientCompletedGroupLunch = HasGroupCompletion(recipientSeat, (int)CampusAction.GroupHaveLunch);
        bool recipientCompletedGroupRest = HasGroupCompletion(recipientSeat, (int)CampusAction.GroupTakeRest);
        int invitationRow = -1;

        if (action >= (int)CampusAction.StudyTogether)
            foreach (int invitedSeat in recipient.Status.OtherInvitations(initiatorSeat))
            {
                if (HasUnlovedInvitation(invitedSeat))
                {
                    invitationRow = 38;

                    break;
                }

                invitationRow = 39;
            }

        var refusalCount = (int)Math.Min(SocialMaximumRefusals, prior.Refusals);
        int initiatorPopularityTier = PopularityTier(initiatorSeat);
        DayOfWeek weekday = details?.Weekday ?? DayOfWeek.Monday;
        int cycleDay = details?.CycleDay ?? 1;
        var priorAttemptCount = (int)Math.Min(int.MaxValue, prior.Total);
        bool recipientHighestVirtueLovesInitiatorMost = action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter && recipient.Virtue == 4 && IsHighestLove(recipientSeat, initiatorSeat);
        bool specialDoor = action == (int)CampusAction.SpecialDoorEncounter;
        int score = specialDoor ? 0 : rules.Score(action, initiator, recipient, towardInitiator, refusalCount, initiatorPopularityTier, HadAcceptedTalk, invitationRow, recipientCompletedGroupLunch, recipientCompletedGroupRest, aboutSeat, recipientTowardSubject, period, weekday, cycleDay, priorAttemptCount, SchoolDay, recipientHighestVirtueLovesInitiatorMost);

        // 0x5889e0 preserves zero chances and uses the normal guaranteed score for Grumble.
        if (score != 0 && initiator.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            score = action == (int)CampusAction.Grumble ? GuaranteedResponseChance : ForcedPlayerResponseChance;

        int response = playerResponse ?? (int)CampusResponse.Refused;

        if (playerResponse is null && score > 0 && draw() % ResponseLotterySize <= score)
        {
            response = (int)CampusResponse.Accepted;

            if (score < GuaranteedResponseChance && recipient.HasTrait(PardonTraitIndex))
            {
                int ignoreDraw = draw();

                if (rules.Ignores(action, ignoreDraw))
                    response = (int)CampusResponse.Pardon;
            }
        }
        else if (playerResponse is null && score <= 0)
        {
            _ = draw();
        }

        AauNpcReplyContext? moduleReply = playerResponse is null && Modules is { WatchesNpcReply: true } modules ? modules.BeforeNpcReply(recipientSeat, new AauNpcReplyContext(initiatorSeat, action, response, score), draw) : null;

        if (moduleReply is not null)
        {
            if (!ModuleReplyParticipantsCurrent(initiator, recipient))
                return null;

            response = moduleReply.Response;
            score = moduleReply.Chance;
        }

        int completedAction = action;
        bool manualPlayerPair = !GameSession.EffectiveAutoPlayer && (initiator.IsPlayer || recipient.IsPlayer);

        if (manualPlayerPair && action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter)
        {
            completedAction = NormalizeManualHomeStudy(action, response, score, playerResponse.HasValue);

            if (playerResponse.HasValue)
                action = completedAction;
        }

        bool campusTime = details is not null && IsCampusTime(details, period);

        //458D70 commits the manual answer before542FD0/53C5F0 read the
        //transient action counters.587C00/588A80 reads them before the tally.
        if (playerResponse.HasValue)
            RecordOutcome();

        int relationshipEffectRow = RelationshipRow();

        if (playerResponse.HasValue)
        {
            Relationship(false);
            Relationship(true);
            Mood(false);
            Mood(true);
        }
        else
        {
            Relationship(true);
            Relationship(false);
            Mood(true);
            Mood(false);
        }

        var outcome = new CampusSocialOutcome(completedAction, initiatorSeat, recipientSeat, response, score, relationshipEffectRow, aboutSeat);
        CompleteModuleNpcReply(recipientSeat, moduleReply, draw);

        if (moduleReply is not null && !ModuleReplyParticipantsCurrent(initiator, recipient))
            return null;

        beforeEffects?.Invoke(outcome);

        if (!playerResponse.HasValue)
            RecordOutcome();

        initiator.RefreshContactHistory(recipientSeat);
        recipient.RefreshContactHistory(initiatorSeat);
        recipient.RefreshGrievance(initiatorSeat);
        RefreshAcceptedAgreementOpinions(initiator, recipient, response);

        // 43CDBB and 43CDE9 refresh encounter interest even when a reply has no relationship effects.
        if (!manualPlayerPair)
            RefreshEncounterOpinions(initiator, recipient);

        return outcome;

        bool RepeatedRefusal()
        {
            uint attempts = _recent.GetValueOrDefault(attemptKey).Total;

            return response == (int)CampusResponse.Refused && action != (int)CampusAction.Grumble && unchecked(attempts + 1) >= RepeatedAttemptBoundary;
        }

        bool HasUnlovedInvitation(int invitedSeat)
        {
            (int recipientSeat, int invitedSeat) invitationKey = (recipientSeat, invitedSeat);
            bool hasRelation = _relationships.TryGetValue(invitationKey, out CampusSocialRelation? relation);

            return hasRelation && relation!.Levels[0] != 0 && relation.Levels[1] != 0;
        }

        bool HadAcceptedTalk(int talk)
        {
            (int recipientSeat, int initiatorSeat, int talk) talkKey = (recipientSeat, initiatorSeat, talk);
            CampusActionRecord talkAttempts = _recent.GetValueOrDefault(talkKey);

            return talkAttempts.Acceptances > 0;
        }

        int RelationshipRow()
        {
            bool repeated = RepeatedRefusal();

            if (specialDoor && response == (int)CampusResponse.Refused && !repeated)
                return SpecialDoorRelationshipRow;

            return CampusSocialRules.EffectRow(action, response, repeated, towardInitiator, recipientCompletedGroupLunch, campusTime);
        }

        void Relationship(bool initiatorOwns)
        {
            Actor relationshipOwner = initiatorOwns ? initiator : recipient;
            Actor relationshipTarget = initiatorOwns ? recipient : initiator;
            CampusSocialRelation relation = initiatorOwns ? towardRecipient : towardInitiator;
            CampusSocialRelation? toSubject = initiatorOwns ? initiatorTowardSubject : recipientTowardSubject;
            int effectRow = RelationshipRow();
            int block = initiatorOwns ? InitiatorRelationshipBlock : RecipientRelationshipBlock;
            var appliedRelationship = false;

            if (effectRow >= 0)
                appliedRelationship = rules.ApplyRelationship(effectRow, block, relationshipOwner, relationshipTarget, relation, draw);

            if (!appliedRelationship && subject is not null)
                rules.ApplyAboutRelationship(action, response, initiatorOwns, aboutIsInitiator, relationshipOwner, relationshipTarget, subject, relation, toSubject, draw);
        }

        void Mood(bool initiatorOwns)
        {
            //53C7A0 emits69 while selecting each repeated-refusal mood row;
            //its native union policy makes the second emission idempotent.
            bool repeated = RepeatedRefusal();

            if (repeated)
                recipient.Status.RecordEvent(RepeatedRefusalHistoryType, 0, initiatorSeat);

            int effectRow;

            if (response == (int)CampusResponse.Pardon)
                effectRow = PardonMoodRow;
            else if (repeated)
                effectRow = RepeatedMoodRow;
            else if (specialDoor && response == (int)CampusResponse.Refused)
                effectRow = SpecialDoorMoodRow;
            else
                effectRow = CampusSocialRules.EffectRow(action, response, false, towardInitiator, recipientCompletedGroupLunch, campusTime);

            Actor moodOwner = initiatorOwns ? initiator : recipient;
            Actor sourceActor = initiatorOwns ? recipient : initiator;
            CampusSocialRelation relation = initiatorOwns ? towardRecipient : towardInitiator;
            CampusSocialRelation? toSubject = initiatorOwns ? initiatorTowardSubject : recipientTowardSubject;
            int block = initiatorOwns ? InitiatorMoodBlock : RecipientMoodBlock;
            var appliedMood = false;

            if (effectRow >= 0)
                appliedMood = rules.ApplyMood(effectRow, block, moodOwner, draw, sourceActor);

            if (!appliedMood && subject is not null)
                rules.ApplyAboutMood(action, response, initiatorOwns, aboutIsInitiator, moodOwner, sourceActor, relation, toSubject, draw);
        }

        void RecordOutcome()
        {
            RecordPublicPairContact(_actors[initiatorSeat], _actors[recipientSeat]);

            // 455760 records ordinary outcomes before 5193F0/519390 advance the action tallies.
            if (action == (int)CampusAction.Apologize)
            {
                initiator.Status.ResolveApology(initiatorSeat, recipientSeat);
                recipient.Status.ResolveApology(initiatorSeat, recipientSeat);

                if (response == (int)CampusResponse.Accepted)
                    recipient.ClearApologyFlags(initiatorSeat);
            }

            if (response == (int)CampusResponse.Pardon)
                recipient.Status.RecordEvent(PardonHistoryType, 1, initiatorSeat);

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

                initiator.Status.RecordEvent(aboutHistoryType, response, initiatorSeat, recipientSeat, subject.Seat);
                recipient.Status.RecordEvent(aboutHistoryType, response, initiatorSeat, recipientSeat, subject.Seat);
                bool manualPlayerAnswer = recipient.IsPlayer && !GameSession.EffectiveAutoPlayer;

                if (action == (int)CampusAction.AskAboutLove && response == (int)CampusResponse.Accepted && !aboutIsInitiator && initiator.HasLover(recipientSeat) && (manualPlayerAnswer || recipientTowardSubject?.Levels[0] == 0))
                    initiator.RecordRomanticConcern(recipientSeat);
            }

            if (action is (int)CampusAction.GoToClass or (int)CampusAction.GoHome && response == (int)CampusResponse.Accepted)
            {
                int travelHistoryType = action == (int)CampusAction.GoToClass ? 32 : 33;
                initiator.Status.RecordEvent(travelHistoryType, 0, initiatorSeat, recipientSeat);
                recipient.Status.RecordEvent(travelHistoryType, 0, initiatorSeat, recipientSeat);
            }

            RecordPairAction(initiator, recipient, completedAction, response);
        }
    }

    private void RecordPairAction(Actor initiator, Actor recipient, int action, int response)
    {
        initiator.Status.RecordAction(recipient.Seat, action, response, true);
        recipient.Status.RecordAction(initiator.Seat, action, response, false);
        (int, int, int action) pair = (initiator.Seat, recipient.Seat, action);
        _recent[pair] = _recent.GetValueOrDefault(pair).Add(response);
        _daily[pair] = _daily.GetValueOrDefault(pair).Add(response);
    }

    internal int MoodAxis(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Mood.Mode : SocialDefaultMoodAxis;

    internal int PopularityTier(int seat) => !_popularityDirty && _popularityTiers is not null && (uint)seat < _popularityTiers.Length ? _popularityTiers[seat] : PopularityTierFromScore(Popularity(seat));

    internal int? LeadingRelationshipAxis(int ownerSeat, int otherSeat)
    {
        (int ownerSeat, int otherSeat) relationshipKey = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation) ? relation.LeadingAxis : null;
    }

    internal int Sociability(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Sociability : SocialDefaultOrdinalTrait;

    internal int Virtue(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Virtue : SocialDefaultOrdinalTrait;

    internal int Orientation(int seat) => _actors.TryGetValue(seat, out Actor? actor) ? actor.Orientation : SocialDefaultOrdinalTrait;

    internal int AbilityGrade(int seat, int abilityKind) => _actors.TryGetValue(seat, out Actor? actor) && (uint)abilityKind < OrdinaryAbilityCount ? actor.Grades[abilityKind] : 0;

    internal int StaminaCapacity(int seat) => _actors.GetValueOrDefault(seat)?.StaminaCapacity() ?? 0;

    internal int Stamina(int seat) => _actors.GetValueOrDefault(seat)?.Stamina ?? 0;

    internal void SetStamina(int seat, int stamina)
    {
        if (_actors.TryGetValue(seat, out Actor? actor))
            actor.Stamina = stamina;
    }

    internal void SpendPeriodStamina(int seat, int cost)
    {
        const int depletedStamina = -1;
        const int maximumStamina = 999;
        SetStamina(seat, Math.Clamp(Stamina(seat) - cost, depletedStamina, maximumStamina));
    }

    internal Actor? ActorAt(int seat) => _actors.GetValueOrDefault(seat);

    internal bool HasTrait(int seat, int nativeIndex) => _actors.TryGetValue(seat, out Actor? actor) && actor.HasTrait(nativeIndex);

    internal int RelationshipLevel(int ownerSeat, int otherSeat, int axis)
    {
        (int ownerSeat, int otherSeat) relationshipKey = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relationship) && (uint)axis < OrdinaryRelationshipAxisCount ? relationship.Levels[axis] : OrdinaryNeutralLevel;
    }

    internal int RelationshipCount(int ownerSeat, int otherSeat, int axis)
    {
        (int ownerSeat, int otherSeat) relationshipKey = (ownerSeat, otherSeat);

        return _relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relationship) && (uint)axis < OrdinaryRelationshipAxisCount ? relationship.Counts[axis] : 0;
    }

    internal int ModuleRelationshipPoints(int owner, int target, int axis) => _relationships.TryGetValue((owner, target), out CampusSocialRelation? relation) ? relation.Points(axis) : 0;

    internal void ApplyModuleRelationship(CampusDirectedPair pair, ReadOnlySpan<int> points, bool replace, Func<int> draw)
    {
        if (!_relationships.TryGetValue((pair.Owner, pair.Target), out CampusSocialRelation? relation))
            return;

        Actor owner = _actors[pair.Owner];
        Actor target = _actors[pair.Target];

        if (replace)
            relation.ResetPoints();

        relation.Apply(points, draw);
        RefreshRelationshipOpinions(owner, target);
    }

    internal bool HasRecentAction(int actorSeat, int recipientSeat, int action)
    {
        (int actorSeat, int recipientSeat, int action) actionHistoryKey = (actorSeat, recipientSeat, action);

        return _recent.ContainsKey(actionHistoryKey);
    }

    internal int RecentRefusals(int actorSeat, int recipientSeat, int action)
    {
        (int actorSeat, int recipientSeat, int action) actionHistoryKey = (actorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(actionHistoryKey).Refusals;
    }

    internal int RecentAcceptances(int actorSeat, int recipientSeat, int action)
    {
        (int actorSeat, int recipientSeat, int action) actionHistoryKey = (actorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(actionHistoryKey).Acceptances;
    }

    internal int RecentAttempts(int initiatorSeat, int recipientSeat, int action)
    {
        (int initiatorSeat, int recipientSeat, int action) actionHistoryKey = (initiatorSeat, recipientSeat, action);

        return (int)_recent.GetValueOrDefault(actionHistoryKey).Total;
    }

    internal bool HasDailyAcceptedSent(int ownerSeat, int action)
    {
        foreach (KeyValuePair<(int Initiator, int Recipient, int Action), CampusActionRecord> entry in _daily)
        {
            if (entry.Key.Initiator == ownerSeat && entry.Key.Action == action && entry.Value.Acceptances != 0)
                return true;
        }

        return false;
    }

    internal bool HasDailyReceived(int ownerSeat, int action, int? sender = null, bool acceptedOnly = false)
    {
        if (sender.HasValue)
            return _daily.TryGetValue((sender.Value, ownerSeat, action), out CampusActionRecord record) && (!acceptedOnly || record.Acceptances != 0);

        foreach (KeyValuePair<(int Initiator, int Recipient, int Action), CampusActionRecord> entry in _daily)
        {
            if (entry.Key.Recipient == ownerSeat && entry.Key.Action == action && (!acceptedOnly || entry.Value.Acceptances != 0))
                return true;
        }

        return false;
    }

    internal bool HasStatusSeatFlag(int ownerSeat, int flaggedSeat) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.HasSeatFlag(flaggedSeat);

    internal bool HasLover(int ownerSeat, int loverSeat) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.HasLover(loverSeat);

    internal bool HasOtherLover(int ownerSeat, int excludedSeat)
    {
        return _actors.TryGetValue(ownerSeat, out Actor? actor) && Enumerable.Range(0, GameSession.SeatCount).Any(seat => seat != excludedSeat && actor.HasLover(seat));
    }

    internal IEnumerable<CampusSocialEvent> History(int ownerSeat, int historyType) => _actors.TryGetValue(ownerSeat, out Actor? actor) ? actor.Status.Events(historyType) : [];

    internal bool HasHistoryEvent(int ownerSeat, int historyType, int? historyValue, int? maxClass, params ReadOnlySpan<int> seats)
    {
        foreach (CampusSocialEvent historyEvent in History(ownerSeat, historyType))
        {
            if ((historyValue is null || historyEvent.Payload == historyValue) && (maxClass is null || historyEvent.Class <= maxClass) && MatchesSeats(historyEvent, seats))
                return true;
        }

        return false;

        static bool MatchesSeats(CampusSocialEvent historyEvent, ReadOnlySpan<int> seats)
        {
            for (var index = 0; index < seats.Length; index++)
            {
                if (!historyEvent.MatchesSeat(index, seats[index]))
                    return false;
            }

            return true;
        }
    }

    internal bool HasHistorySeat(int ownerSeat, int historyType, int maxClass, int participantSeat)
    {
        return History(ownerSeat, historyType).Any(historyEvent =>
        {
            if (historyEvent.Class > maxClass)

                return false;

            var historySeat = (byte)participantSeat;

            return historyEvent.Seats.Contains(historySeat);
        });
    }

    internal bool HasOpinionFlag(int ownerSeat, int otherSeat, int nativeByteOffset) => _actors.TryGetValue(ownerSeat, out Actor? opinionOwner) && opinionOwner.Opinion(otherSeat, nativeByteOffset);

    internal void BeginPeriod()
    {
        _recent.Clear();
        _pendingFights.Clear();
        _pendingEncounters.Clear();
        ClearGroupState();
    }

    partial void ClearGroupState();

    internal void AdvanceDay(DayOfWeek weekday = DayOfWeek.Sunday, Func<int>? draw = null)
    {
        draw ??= CampusRandom.Draw;
        BeginPeriod();
        _daily.Clear();

        foreach (Actor actor in _actors.Values)
        {
            ApplyDayEffects(actor, weekday, draw);

            if (weekday == DayOfWeek.Monday)
            {
                bool exempt = actor.HasTrait(PregnancyAsexualTrait);
                actor.Status.AdvancePregnancy(exempt, draw);
            }

            actor.Status.Age(DayHistoryClass);
            ClearPeriodMoodSourcesForDay(actor);
            actor.AdvanceLoverDays();
            actor.GustOccurred = false;
        }

        InitialDay = false;
    }

    internal void AgeSelectionHistory(int seat)
    {
        if (_actors.TryGetValue(seat, out Actor? actor))
        {
            if (_planningPreferences is not null)
                _agedPlanningEvents ??= new HashSet<CampusSocialEvent>(ReferenceEqualityComparer.Instance);

            actor.AgeSelectionHistory(_agedPlanningEvents);
        }
    }

    internal int? CompleteTraining(int seat, int action, Func<int> draw)
    {
        if (action is < FirstSoloTrainingAction or > LastSoloTrainingAction || seat == GameSession.TeacherSeat || (seat == _playerSeat && !GameSession.EffectiveAutoPlayer) || !_actors.TryGetValue(seat, out Actor? actor) || GetRules() is not { } rules)
            return null;

        int clubCategory = (uint)actor.Club < _clubs.Count ? _clubs[actor.Club].Category : 0;

        int trainingKind = action - FirstSoloTrainingAction;

        return rules.CompleteTraining(trainingKind, clubCategory, actor, draw);
    }

    internal void Load(ClassData? classData)
    {
        _highestPopularityTier = UnknownPopularityTier;
        _mostPopularSeats.Clear();
        AiActivitySource = null;
        ActiveAutonomy = null;
        Ambience = null;
        SchoolDay = null;
        ClearSpecialNotices();
        _actors.Clear();
        _relationships.Clear();
        InvalidateRelationships();
        _daily.Clear();
        BeginPeriod();
        LoadDayState(classData);
        SyncRoster(classData);
    }

    internal void SyncRoster(ClassData? classData, bool newcomers = false)
    {
        _playerSeat = classData?.PlayerSeat ?? -1;
        _clubs = classData?.Clubs ?? [];

        if (classData is null)
            return;

        foreach (int removedSeat in _actors.Keys.Where(seat => !classData.Roster.TryGetValue(seat, out RosterMember? member) || _actors[seat].CharacterId != member.CharacterId).ToArray())
        {
            InvalidateRelationships();
            _actors.Remove(removedSeat);
            _mostPopularSeats.Remove(removedSeat);
            _newcomerSeats.Remove(removedSeat);

            foreach (Actor actor in _actors.Values)
                actor.ClearContact(removedSeat);

            foreach ((int OwnerSeat, int OtherSeat) pair in _relationships.Keys)
            {
                if (pair.OwnerSeat == removedSeat || pair.OtherSeat == removedSeat)
                    _relationships.Remove(pair);
            }

            foreach ((int Initiator, int Recipient, int Action) recentActionKey in _recent.Keys)
            {
                if (recentActionKey.Initiator == removedSeat || recentActionKey.Recipient == removedSeat)
                    _recent.Remove(recentActionKey);
            }

            foreach ((int Initiator, int Recipient, int Action) dailyActionKey in _daily.Keys)
            {
                if (dailyActionKey.Initiator == removedSeat || dailyActionKey.Recipient == removedSeat)
                    _daily.Remove(dailyActionKey);
            }
        }

        Dictionary<Guid, int>? seatsByCharacter = null;
        Dictionary<int, MemberProgress?>? originalBySeat = null;

        foreach ((int seat, RosterMember member) in classData.Roster)
        {
            if (_actors.TryGetValue(seat, out Actor? actor))
            {
                actor.Club = member.Club;
                actor.IsPlayer = seat == _playerSeat;

                continue;
            }

            MemberProgress? original = SavedProgress(seat);
            seatsByCharacter ??= classData.Roster.ToDictionary(static entry => entry.Value.CharacterId, static entry => entry.Key);

            var newActor = new Actor(seat, member, original, seatsByCharacter)
            {
                IsPlayer = seat == _playerSeat,
                ActivityOpinionState = this
            };

            InvalidateRelationships();
            _actors.Add(seat, newActor);

            foreach (Actor observer in _actors.Values)
                observer.InvalidateActivityOpinion(seat);

            if (newcomers && !InitialDay && !_newcomerSeats.Contains(seat))
                _newcomerSeats.Add(seat);
        }

        foreach (int ownerSeat in _actors.Keys)
        {
            foreach (int otherSeat in _actors.Keys)
            {
                (int ownerSeat, int otherSeat) relationshipKey = (ownerSeat, otherSeat);

                if (ownerSeat == otherSeat || _relationships.ContainsKey(relationshipKey))
                    continue;

                RelationProgress? saved = null;

                if (SavedProgress(ownerSeat) is { } ownerProgress && SavedProgress(otherSeat) is not null)
                    ownerProgress.Relationships.TryGetValue(classData.Roster[otherSeat].CharacterId, out saved);

                var relation = new CampusSocialRelation(saved, _actors[ownerSeat], otherSeat);
                _relationships.Add(relationshipKey, relation);
            }
        }

        MemberProgress? SavedProgress(int seat)
        {
            originalBySeat ??= [];

            if (!originalBySeat.TryGetValue(seat, out MemberProgress? progress))
            {
                progress = classData.ProgressForSeat(seat);
                originalBySeat.Add(seat, progress);
            }

            return progress;
        }
    }

    internal void RebindSavedCards(ClassData classData)
    {
        foreach ((int seat, Actor actor) in _actors)
        {
            actor.Card = WithUpdatedCard(seat, classData.Roster[seat]).NativeCard!;
            actor.InvalidateActivityOpinionTargets();
        }

        _playerSeat = classData.PlayerSeat;
    }

    internal RosterMember WithUpdatedCard(int seat, RosterMember member) => _actors.TryGetValue(seat, out Actor? actor) && (actor.Trained || actor.EncounterCardChanged || actor.CardChanged) ? actor.WithUpdatedCard(member) : member;

    private static int PopularityTierFromScore(int score)
    {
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
        var score = 0;

        foreach (int ownerSeat in _actors.Keys)
        {
            if (ownerSeat == seat || !_relationships.TryGetValue((ownerSeat, seat), out CampusSocialRelation? relation))
                continue;

            score = checked(score + PopularityContribution(relation));
        }

        return score;
    }

    private static int PopularityContribution(CampusSocialRelation relation) => relation.Counts[LoveRelationshipAxis] * SocialLovePopularityWeight + relation.Counts[LikeRelationshipAxis];

    private CampusSocialRules? GetRules()
    {
        if (!_loadedRules)
        {
            _loadedRules = true;
            _rules = CampusSocialRules.Load(_read, RefreshRelationshipOpinions);

            if (_rules is not null)
                _rules.Modules = Modules;
        }

        return _rules;
    }

    internal sealed partial class Actor
    {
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
        private const int ActorApologyFlagsOffset = 0x45;
        private const int ActorApologyFlagCount = 10;
        private const int ActorGrievanceFlagThreshold = 3;
        private const int ActorConcernFlagsOffset = 0x50;
        private const int ActorConcernFlagCount = 6;
        private const byte NpcContactLocked = 1;
        private const int LoadStaminaLimit = 1000;
        private readonly int[] _abilityTiers;
        private readonly Dictionary<int, OpinionProgress> _changedOpinions = [];
        private readonly HashSet<int> _clearedContacts = new();
        private readonly Dictionary<int, LoverProgress> _lovers = [];
        private readonly byte[] _traits;
        private Dictionary<int, OpinionProgress>? _opinions;

        internal Actor(int seat, RosterMember member, MemberProgress? saved, Dictionary<Guid, int> seatsByCharacter)
        {
            Seat = seat;
            CharacterId = member.CharacterId;
            Card = member.NativeCard!;
            Gender = member.Gender;
            Personality = member.Personality;
            EncounterName = $"{member.Family} {member.Given}".Trim();
            Club = member.Club;
            // 0x537E80 writes these fields individually, omitting the in-memory padding bytes.
            RosterCard.CampusCardAbilities abilities = RosterCard.ReadCampusAbilities(Card);
            Grades = abilities.Grades;
            AbilityValues = abilities.Values;
            Stamina = Math.Min(LoadStaminaLimit, StaminaCapacity());
            _abilityTiers = abilities.Tiers;
            RosterCard.CampusCardTraits traits = RosterCard.ReadCampusTraits(Card);
            Sociability = traits.Sociability;
            Virtue = traits.Virtue;
            Orientation = traits.Orientation;
            _traits = traits.Traits;
            Mood = new CampusSocialMood(this, saved?.Mood);

            if (saved is not null)
            {
                _opinions = RestoreOpinions(saved.Opinions, seatsByCharacter);

                foreach ((Guid identity, LoverProgress lover) in saved.Lovers)
                {
                    if (seatsByCharacter.TryGetValue(identity, out int partner))
                        _lovers.Add(partner, lover);
                }
            }

            Status = new CampusSocialStatus(saved?.Memory, this);
            InitializeOrdinaryRelationshipSlots(saved, seatsByCharacter);
        }

        internal bool HasSavedSocialState => _opinions is not null;

        internal Guid CharacterId { get; }

        internal int Seat { get; }

        internal bool IsPlayer { get; set; }

        internal byte[] Card { get; set; }

        internal int Gender { get; }

        internal int Personality { get; private set; }

        internal int Club { get; set; }

        internal int Orientation { get; private set; }

        internal int Sociability { get; private set; }

        internal int Virtue { get; private set; }

        internal int[] Grades { get; }

        internal int[] AbilityValues { get; }

        internal CampusSocialMood Mood { get; }

        internal CampusSocialStatus Status { get; private set; }

        internal CampusAiState? NpcStatusOverride { get; set; }

        internal byte NpcInteractionLock { get; set; }

        internal IdleGreetingPhase? RequestedIdlePose { get; set; }

        internal bool IsNpcInteractionLocked => NpcInteractionLock == NpcContactLocked;

        internal bool Trained { get; private set; }

        internal bool CardChanged { get; set; }

        internal int Stamina { get; set; }

        internal int StaminaCapacity() => Math.Max(0, unchecked(AbilityValues[(int)CampusAbility.Intelligence] + AbilityValues[(int)CampusAbility.Strength]) / 2);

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
                _ => (AbilityValues[0] + AbilityValues[1]) / 2
            };

            for (var abilityIndex = 0; abilityIndex < Grades.Length; abilityIndex++)
            {
                int abilityGrade = AbilityValues[abilityIndex] / ActorGradeWidth - 1;
                Grades[abilityIndex] = Math.Max(0, abilityGrade);
            }

            _abilityTiers[(int)CampusAbility.Intelligence] = AbilityTier(AbilityValues[(int)CampusAbility.Intelligence]);
            _abilityTiers[(int)CampusAbility.Strength] = AbilityTier(AbilityValues[(int)CampusAbility.Strength]);

            Trained = true;
        }

        internal RosterMember WithUpdatedCard(RosterMember member)
        {
            // Wardrobe edits can replace the style metadata while this actor remains active.
            byte[] original = member.NativeCard!;
            int previewLength = RosterCard.PreviewLength(original);
            ReadOnlySpan<byte> fields = original.AsSpan(previewLength, RosterCard.V103HeaderSize);
            Span<byte> updated = stackalloc byte[RosterCard.V103HeaderSize];
            fields.CopyTo(updated);
            UpdateCardFields(updated);

            if (updated.SequenceEqual(fields))
                return member;

            var card = (byte[])original.Clone();
            updated.CopyTo(card.AsSpan(previewLength));

            return member with
            {
                NativeCard = card
            };
        }

        internal void UpdateCardFields(Span<byte> fields)
        {
            if (Trained || CardChanged)
                RosterCard.WriteCampusAbilities(fields, _abilityTiers, Grades, AbilityValues);

            WriteEncounterCardFields(fields);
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

        internal bool HasTrait(int traitIndex) => (uint)traitIndex < _traits.Length && _traits[traitIndex] != 0;

        internal bool HasLover(int targetSeat) => (uint)targetSeat < GameSession.SeatCount && ReadLoverProgress(targetSeat).Flag != 0;

        internal bool Opinion(int targetSeat, int opinionFieldOffset)
        {
            if (OpinionEntry(targetSeat) is { } opinion)
                return opinion.Flag(opinionFieldOffset) != 0;

            return HasOpinion(targetSeat) && OpinionProgress.InitialFlag(opinionFieldOffset) != 0;
        }

        private OpinionProgress? OpinionEntry(int targetSeat) => _changedOpinions.GetValueOrDefault(targetSeat) ?? (_clearedContacts.Contains(targetSeat) ? null : _opinions?.GetValueOrDefault(targetSeat));

        internal void ClearApologyFlags(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            OpinionProgress changed = EditOpinion(targetSeat);

            for (int flag = ActorApologyFlagsOffset; flag < ActorApologyFlagsOffset + ActorApologyFlagCount; flag++)
                changed.SetFlag(flag, 0);

            changed.SetFlag(6, 0);
        }

        internal void RefreshContactHistory(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            bool noContactHistory = !Status.Events(0).Any(contactEvent =>
            {
                var historySeat = (byte)targetSeat;

                return contactEvent.Seats.Contains(historySeat);
            });

            SetOpinion(targetSeat, OpinionProgress.NoContactHistoryFlag, noContactHistory);
        }

        internal void RefreshGrievance(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            bool hasGrievance = !HasTrait(35) && Enumerable.Range(ActorApologyFlagsOffset, ActorApologyFlagCount).Count(apologyFlagOffset => Opinion(targetSeat, apologyFlagOffset)) >= ActorGrievanceFlagThreshold;
            SetOpinion(targetSeat, 6, hasGrievance);
        }

        internal void RecordRomanticConcern(int targetSeat)
        {
            if (!HasOpinion(targetSeat))
                return;

            if (!Opinion(targetSeat, 0x51))
            {
                SetOpinion(targetSeat, 0x51, true);
                ResetConcernDays(targetSeat);
            }

            RefreshRomanticConcern(targetSeat);
        }

        internal void SetOpinion(int targetSeat, int opinionFieldOffset, bool enabled)
        {
            byte nextFlag = enabled ? (byte)1 : (byte)0;

            if (ReadOpinionFlag(targetSeat, opinionFieldOffset) != nextFlag)
                SetOpinionFlag(targetSeat, opinionFieldOffset, nextFlag);
        }

        private byte ReadOpinionFlag(int targetSeat, int opinionFieldOffset) => OpinionEntry(targetSeat)?.Flag(opinionFieldOffset) ?? OpinionProgress.InitialFlag(opinionFieldOffset);

        private void SetOpinionFlag(int targetSeat, int opinionFieldOffset, byte strength)
        {
            EditOpinion(targetSeat).SetFlag(opinionFieldOffset, strength);
        }

        private OpinionProgress EditOpinion(int targetSeat)
        {
            if (!_changedOpinions.TryGetValue(targetSeat, out OpinionProgress? changed))
            {
                changed = OpinionEntry(targetSeat)?.Copy() ?? OpinionProgress.Initial();
                _changedOpinions.Add(targetSeat, changed);
            }

            return changed;
        }

        internal bool HasOpinion(int targetSeat) => _opinions is null || _clearedContacts.Contains(targetSeat) || _opinions.ContainsKey(targetSeat);

        internal void ClearContact(int targetSeat)
        {
            InvalidateActivityOpinion(targetSeat);
            _clearedContacts.Add(targetSeat);
            _changedOpinions[targetSeat] = OpinionProgress.Initial();
            _ordinarySavedRelationshipSlots.Remove(targetSeat);
            SetRomanceLover(targetSeat, false);
            SetCompatibility(targetSeat, 0);
            _moodSources.RemoveWhere(moodSource => moodSource.SourceSeat == targetSeat);
            Status.ClearContact(targetSeat);
        }

        internal bool HasEvent(int historyType, int? historyValue, int? maxClass, int firstSeat, int secondSeat = -1, int thirdSeat = -1)
        {
            return Status.Events(historyType).Any(historyEvent => (historyValue is null || historyEvent.Payload == historyValue) && (maxClass is null || historyEvent.Class <= maxClass) && historyEvent.Matches(firstSeat, secondSeat, thirdSeat));
        }
    }
}