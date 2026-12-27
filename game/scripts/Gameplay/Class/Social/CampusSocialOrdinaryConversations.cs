using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int SocialMaximumRefusals = 3;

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
}