using AAReborn.Characters.Personalities;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int InsultOpinionExemptionTrait = 31;
    private CampusConflictRules? _conflictRules;
    private bool _loadedConflictRules;

    internal bool CanResolveConflict(int action, int initiator, int recipient, int? subject = null)
    {
        if (action is not (>= (int)CampusAction.Insult and <= (int)CampusAction.ForceEncounter or >= (int)CampusAction.Caress and <= (int)CampusAction.MeetLater or >= (int)CampusAction.RequestMassage and <= (int)CampusAction.LewdReward or (int)CampusAction.GustOfWind) || initiator == recipient || !_actors.ContainsKey(initiator) || !_actors.ContainsKey(recipient))
            return false;

        if (action == (int)CampusAction.Insult && CampusSocialRules.AdditionalFlag("disable_insults_and_rumors"))
            return false;

        if (action == (int)CampusAction.Fight && CampusSocialRules.AdditionalFlag("disable_violence"))
            return false;

        if (action == (int)CampusAction.AskAboutSexWithSomeone)
        {
            if (subject is not { } about || about == initiator || about == recipient || !_actors.ContainsKey(about))
                return false;
        }
        else if (action == (int)CampusAction.AskToIgnore ? subject is not { } seat || !CanDiscuss(action, initiator, recipient, seat) : subject is not null)
        {
            return false;
        }

        return GetConflictRules() is not null && GetRules() is not null && (action != (int)CampusAction.Fight || LoadActivityRelationships() is not null);
    }

    private CampusConflictRules? GetConflictRules()
    {
        if (!_loadedConflictRules)
        {
            _loadedConflictRules = true;
            _conflictRules = CampusConflictRules.Load(_read);
        }

        return _conflictRules;
    }

    internal bool CanPlanPublicCommand(int action, int initiator, int recipient) => action is (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear && initiator != recipient && _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient) && !HasAcceptedIgnoreRequest(recipient, initiator) && GetConflictRules() is not null && GetRules() is not null;

    internal CampusSocialOutcome? ResolveConflict(
        int action, int initiator, int recipient, int? subject = null, Func<int>? draw = null, int? initiatorDestination = null, bool recipientHasPendingMeeting = false, bool destinationUnoccupied = false, int? meetingRoom = null, int actionGroupIndex = 0, bool witnessedFight = false, Action<CampusSocialOutcome>? beforeEffects = null, int? conversationRoom = null, int cycleDay = 1, int roomOccupants = 2, int? playerResponse = null, bool hasEncounterWitness = false,
        Action<CampusSocialOutcome>? beforeOutcomeHistory = null, ClassData? details = null, CampusPeriod period = CampusPeriod.Home, CampusDeferredCommand? displacedCommand = null, int? ordinaryFollowRoom = null)
    {
        if (!CanResolveConflict(action, initiator, recipient, subject) || (action == (int)CampusAction.MeetLater && meetingRoom is null))
            return null;

        draw ??= CampusRandom.Draw;
        Actor asker = _actors[initiator];
        Actor responder = _actors[recipient];
        bool followerCrossing = action == (int)CampusAction.FollowMe && initiatorDestination.HasValue;

        if (followerCrossing && !responder.HasOpinion(initiator))
            return null;

        CampusSocialRelation towardAsker = _relationships[(recipient, initiator)];
        CampusSocialRelation towardResponder = _relationships[(initiator, recipient)];
        (int initiator, int recipient, int action) conversationKey = (initiator, recipient, action);
        CampusActionRecord prior = _recent.GetValueOrDefault(conversationKey);
        bool priorForcedAcceptance = responder.Status.ActionHistory(initiator, (int)CampusAction.ForceEncounter, false).Acceptances > 0;
        bool isRequestAction = action is >= (int)CampusAction.RequestMassage and <= (int)CampusAction.LewdReward;
        bool manualReply = playerResponse.HasValue || (asker.IsPlayer && !GameSession.EffectiveAutoPlayer);
        bool usesAffectionFamily = isRequestAction || action is >= (int)CampusAction.Caress and <= (int)CampusAction.InviteToEncounter;
        bool highestLove = usesAffectionFamily && IsHighestLove(recipient, initiator);
        bool initiatorHasLover = asker.HasLover(recipient) || HasOtherLover(initiator, recipient);
        bool pendingMeeting = recipientHasPendingMeeting || responder.Status.HasMeetings;
        bool recipientHasOtherLover = HasOtherLover(recipient, initiator);
        bool receivedReprimand = HasDailyReceived(recipient, (int)CampusAction.Reprimand, acceptedOnly: true);
        bool receivedFriendlinessAdvice = HasDailyReceived(recipient, (int)CampusAction.EncourageFriendliness, acceptedOnly: true);
        int ambienceRow = ResponseAmbienceFactorRow();

        int responseScore = action == (int)CampusAction.GustOfWind
            ? 0
            : _conflictRules!.Score(action, asker, responder, towardAsker, prior, ordinaryFollowRoom ?? initiatorDestination, pendingMeeting, ordinaryFollowRoom.HasValue || destinationUnoccupied, priorForcedAcceptance, highestLove, recipientHasOtherLover, initiatorHasLover, receivedReprimand, receivedFriendlinessAdvice, witnessedFight, conversationRoom, cycleDay, roomOccupants, hasEncounterWitness, ambienceRow, period, details?.Weekday ?? DayOfWeek.Monday, AiActivity(initiator).PartnerSeat);

        if (responseScore != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            responseScore = ForcedPlayerResponseChance;

        CampusSocialRules rules = _rules!;
        int response = playerResponse ?? (int)CampusResponse.Refused;

        if (playerResponse is null)
        {
            int roll = draw() % ResponseLotterySize;

            if (responseScore > 0 && roll <= responseScore)
            {
                response = (int)CampusResponse.Accepted;

                if (responseScore < GuaranteedResponseChance && responder.HasTrait(PardonTraitIndex))
                {
                    // 587EA0 keeps the accepted crossing after consuming the Pardon roll.
                    int ignoreDraw = draw();

                    if (!followerCrossing && rules.Ignores(action, ignoreDraw))
                        response = (int)CampusResponse.Pardon;
                }
            }
        }

        AauNpcReplyContext? moduleReply = null;
        Actor? replySubject = null;

        // 587C00 exits before 588A80 for Gust of Wind.
        if (playerResponse is null && action != (int)CampusAction.GustOfWind && Modules is { WatchesNpcReply: true } modules)
        {
            replySubject = subject is { } about ? _actors[about] : null;
            moduleReply = modules.BeforeNpcReply(recipient, new AauNpcReplyContext(initiator, action, response, responseScore), draw);

            if (!ModuleReplyParticipantsCurrent(asker, responder, replySubject))
                return null;

            response = moduleReply.Response;
            responseScore = moduleReply.Chance;
        }

        if (playerResponse.HasValue)
            RecordOutcome();

        int relationshipRow = CurrentEffects().Relationship;
        var outcome = new CampusSocialOutcome(action, initiator, recipient, response, responseScore, relationshipRow, subject);

        if (playerResponse.HasValue)
            beforeEffects?.Invoke(outcome);

        ReplyOrder effects = OrderReplyEffects(playerResponse.HasValue, new ReplySide(asker, towardResponder, InitiatorRelationshipBlock, InitiatorMoodBlock), new ReplySide(responder, towardAsker, RecipientRelationshipBlock, RecipientMoodBlock));
        Relationship(effects.First.Owner, effects.Second.Owner, effects.First.Relation, effects.First.RelationshipBlock);
        Relationship(effects.Second.Owner, effects.First.Owner, effects.Second.Relation, effects.Second.RelationshipBlock);
        Mood(effects.First.Owner, effects.First.MoodBlock);
        Mood(effects.Second.Owner, effects.Second.MoodBlock);

        if (moduleReply is not null)
        {
            CompleteModuleNpcReply(recipient, moduleReply, draw);

            if (!ModuleReplyParticipantsCurrent(asker, responder, replySubject))
                return null;
        }

        if (!playerResponse.HasValue)
            //45B360 selects the sender's reply after587C00 effects and before
            //455760 histories. NPC low-talk selection uses this same phase.
            beforeEffects?.Invoke(outcome);

        // 587EA0 applies the response effects without recording a new conversation.
        if (followerCrossing)
            return outcome;

        beforeOutcomeHistory?.Invoke(outcome);

        if (!playerResponse.HasValue)
        {
            RecordOutcome();
        }
        else if (response == (int)CampusResponse.Accepted && action == (int)CampusAction.Kiss)
        {
            //Manual46 is not exposed by Incoming. Preserve its existing backend
            //timing here; the native UI records the kiss later in459590.
            asker.Status.RecordEvent(4, 0, recipient);
            responder.Status.RecordEvent(4, 0, initiator);
        }

        if (action == (int)CampusAction.AskAboutSexWithSomeone && response == (int)CampusResponse.Accepted)
            asker.RecordConversationConcern(recipient, subject);

        if (action == (int)CampusAction.Insult && !responder.HasTrait(InsultOpinionExemptionTrait))
        {
            responder.SetOpinion(initiator, 0x47, true); // 0x520EF0
            asker.RefreshContactHistory(recipient);
        }

        responder.RefreshContactHistory(initiator);
        responder.RefreshGrievance(initiator);
        RefreshAcceptedAgreementOpinions(asker, responder, response);

        if (action == (int)CampusAction.Fight && response == (int)CampusResponse.Accepted)
            _pendingFights.Add(outcome);

        if (action is (int)CampusAction.ForceEncounter or (int)CampusAction.InviteToEncounter && response == (int)CampusResponse.Accepted)
            _pendingEncounters.Add(outcome);

        return outcome;

        void RecordOutcome()
        {
            if (response == (int)CampusResponse.Accepted && action == (int)CampusAction.ExchangeItems)
            {
                CreatorItem itemCategory = CampusConflictRules.ExchangeCategory(asker, responder, towardResponder);
                asker.ExchangeItem(responder, itemCategory);
            }

            if (response == (int)CampusResponse.Accepted && action == (int)CampusAction.LewdPromise && manualReply)
            {
                asker.Status.RecordEncounterAgreement(recipient, true, cycleDay, period);
                responder.Status.RecordEncounterAgreement(initiator, false, cycleDay, period);
            }

            // 0x455760 stores the Ignore request and the common conflict result before advancing action tallies.
            if (action == (int)CampusAction.AskToIgnore && subject is { } ignoredSeat)
            {
                asker.Status.RecordEvent(IgnoreRequestHistoryType, response, initiator, recipient, ignoredSeat);
                responder.Status.RecordEvent(IgnoreRequestHistoryType, response, initiator, recipient, ignoredSeat);
            }

            if (action is >= (int)CampusAction.AskToIgnore and <= (int)CampusAction.ForceEncounter)
            {
                int acceptanceValue = response == (int)CampusResponse.Accepted ? 1 : 0;
                //455760 reads this qualifier at the route's history phase: before
                //manual effects, after automatic effects. Only Value is saved.
                int nonLovedAcceptance = acceptanceValue != 0 && towardResponder.Levels[0] != 0 ? 1 : 0;
                asker.Status.RecordRuntimeEvent(66, acceptanceValue, nonLovedAcceptance, initiator, recipient);
                responder.Status.RecordRuntimeEvent(66, acceptanceValue, nonLovedAcceptance, initiator, recipient);
            }

            if (response == (int)CampusResponse.Accepted && action == (int)CampusAction.MeetLater && meetingRoom is { } room)
            {
                int savedAction = displacedCommand?.Action ?? MeetingSavedAction(asker, playerResponse);
                asker.Status.RecordMeeting(recipient, room, true, displacedCommand?.Group ?? actionGroupIndex, savedAction, displacedCommand?.AboutSeat ?? -1);
                responder.Status.RecordMeeting(initiator, room, false);
            }

            if (response == (int)CampusResponse.Accepted && action is (int)CampusAction.Kiss or (int)CampusAction.RequestKiss && !playerResponse.HasValue)
            {
                asker.Status.RecordEvent(4, 0, recipient);
                responder.Status.RecordEvent(4, 0, initiator);
            }

            if (response == (int)CampusResponse.Accepted && action == (int)CampusAction.Touch)
                asker.Status.RecordEvent(5, 0, recipient);

            if (response == (int)CampusResponse.Refused && action == (int)CampusAction.InviteToEncounter)
            {
                asker.Status.RecordEvent(72, 0, recipient, initiator);
                responder.Status.RecordEvent(72, 0, recipient, initiator);
            }

            if (response == (int)CampusResponse.Pardon)
                responder.Status.RecordEvent(71, 1, initiator);

            RecordPairAction(asker, responder, action, response);
        }

        bool RepeatedRefusal()
        {
            uint attempts = _recent.GetValueOrDefault(conversationKey).Total;

            return response == (int)CampusResponse.Refused && action != (int)CampusAction.LewdReward && (usesAffectionFamily || action is (int)CampusAction.GoAway or (int)CampusAction.MeetLater or (int)CampusAction.GustOfWind) && unchecked(attempts + 1) >= RepeatedAttemptBoundary;
        }

        CampusConflictEffects CurrentEffects()
        {
            CampusActionRecord attempts = _recent.GetValueOrDefault(conversationKey);
            bool repeated = RepeatedRefusal();
            bool acceptedPreviously = attempts.Acceptances != 0;
            bool refusedThisPeriod = attempts.Refusals != 0;

            return CampusConflictRules.Effects(action, response, repeated, asker, responder, towardAsker, acceptedPreviously, cycleDay, roomOccupants, initiatorHasLover, refusedThisPeriod);
        }

        void Relationship(Actor owner, Actor other, CampusSocialRelation relation, int block)
        {
            if (action == (int)CampusAction.AskAboutSexWithSomeone && response != (int)CampusResponse.Pardon)
            {
                Actor about = _actors[subject!.Value];
                CampusSocialRelation aboutRelation = _relationships[(owner.Seat, about.Seat)];
                rules.ApplyAboutRelationship(action, response, owner == asker, false, owner, other, about, relation, aboutRelation, draw);

                return;
            }

            int effectRow = CurrentEffects().Relationship;

            if (effectRow >= 0)
                rules.ApplyRelationship(effectRow, block, owner, other, relation, draw);
        }

        void Mood(Actor owner, int block)
        {
            if (action == (int)CampusAction.AskAboutSexWithSomeone && response != (int)CampusResponse.Pardon)
            {
                Actor sourceActor = owner == asker ? responder : asker;
                CampusSocialRelation relation = _relationships[(owner.Seat, sourceActor.Seat)];
                CampusSocialRelation aboutRelation = _relationships[(owner.Seat, subject!.Value)];
                rules.ApplyAboutMood(action, response, owner == asker, false, owner, sourceActor, relation, aboutRelation, draw);

                return;
            }

            if (RepeatedRefusal())
                responder.Status.RecordEvent(69, 0, initiator);

            int effectRow = CurrentEffects().MoodRow;

            if (effectRow >= 0)
            {
                Actor sourceActor = responder;

                if (owner == responder)
                    sourceActor = asker;

                rules.ApplyMood(effectRow, block, owner, draw, sourceActor);
            }
        }
    }
}