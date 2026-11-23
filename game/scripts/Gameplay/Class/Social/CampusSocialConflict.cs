using System.Buffers.Binary;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;
using AAReborn.Modules.Compatibility.AA2U;
using AAReborn.Settings;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int InsultOpinionExemptionTrait = 31;
    private const int FightWinnerEffectRow = 32;
    private const int FightLoserEffectRow = 33;
    private const int FightVictoryCounter = 0;
    private const int ClassesSkippedCounter = 1;
    private CampusConflictRules? _conflictRules;
    private bool _loadedConflictRules;
    private readonly HashSet<CampusSocialOutcome> _pendingFights = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<CampusSocialOutcome> _pendingEncounters = new(ReferenceEqualityComparer.Instance);

    internal static bool IsEncounterConversation(int action)
    {
        return action is (int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter;
    }

    internal bool CanResolveConflict(
        int action,
        int initiator,
        int recipient,
        int? subject = null)
    {
        if (action is not (>= (int)CampusAction.Insult and <= (int)CampusAction.ForceEncounter or >= (int)CampusAction.Caress and <= (int)CampusAction.MeetLater or >= (int)CampusAction.RequestMassage and <= (int)CampusAction.LewdReward or (int)CampusAction.GustOfWind) || initiator == recipient ||
            !_actors.ContainsKey(initiator) || !_actors.ContainsKey(recipient))
        {
            return false;
        }

        if (action == (int)CampusAction.Insult && CampusSocialRules.AdditionalFlag("disable_insults_and_rumors"))
        {
            return false;
        }

        if (action == (int)CampusAction.Fight && CampusSocialRules.AdditionalFlag("disable_violence"))
        {
            return false;
        }

        if (action == (int)CampusAction.AskAboutSexWithSomeone)
        {
            if (subject is not { } about || about == initiator || about == recipient || !_actors.ContainsKey(about))
            {
                return false;
            }
        }
        else if (action == (int)CampusAction.AskToIgnore ? subject is not { } seat || !CanDiscuss(
            action,
            initiator,
            recipient,
            seat) : subject is not null)
        {
            return false;
        }

        return GetConflictRules() is not null && GetRules() is not null &&
            (action != (int)CampusAction.Fight || LoadActivityRelationships() is not null);
    }

    private CampusConflictRules? GetConflictRules()
    {
        if (!_loadedConflictRules)
        {
            _loadedConflictRules = true;
            _conflictRules = CampusConflictRules.Load(
                _read);
        }

        return _conflictRules;
    }

    internal bool CanPlanPublicCommand(int action, int initiator, int recipient)
    {
        return action is (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear && initiator != recipient && _actors.ContainsKey(initiator) &&
        _actors.ContainsKey(recipient) && !HasFightIgnoreHistory(recipient, initiator) &&
        GetConflictRules() is not null && GetRules() is not null;
    }

    internal CampusSocialOutcome? ResolveConflict(
        int action,
        int initiator,
        int recipient,
        int? subject = null,
        Func<int>? draw = null,
        int? initiatorDestination = null,
        bool recipientHasPendingMeeting = false,
        bool destinationUnoccupied = false,
        int? meetingRoom = null,
        int actionGroupIndex = 0,
        bool witnessedFight = false,
        Action<CampusSocialOutcome>? beforeEffects = null,
        int? conversationRoom = null,
        int cycleDay = 1,
        int roomOccupants = 2,
        int? playerResponse = null,
        bool hasEncounterWitness = false,
        Action<CampusSocialOutcome>? beforeOutcomeHistory = null,
        ClassData? details = null,
        CampusPeriod period = CampusPeriod.Home,
        CampusDeferredCommand? displacedCommand = null,
        int? ordinaryFollowRoom = null)
    {
        if (!CanResolveConflict(
            action,
            initiator,
            recipient,
            subject) || action == (int)CampusAction.MeetLater && meetingRoom is null)
        {
            return null;
        }

        draw ??= Draw;
        var asker = _actors[initiator];
        var responder = _actors[recipient];
        bool followerCrossing = action == (int)CampusAction.FollowMe && initiatorDestination.HasValue;
        if (followerCrossing && !responder.HasOpinion(initiator))
            return null;

        var towardAsker = _relationships[(recipient, initiator)];
        var towardResponder = _relationships[(initiator, recipient)];
        var conversationKey = (initiator, recipient, action);
        var prior = _recent.GetValueOrDefault(conversationKey);
        bool priorForcedAcceptance = responder.Status.ActionHistory(initiator, (int)CampusAction.ForceEncounter, sent: false).Acceptances > 0;
        bool isRequestAction = action is >= (int)CampusAction.RequestMassage and <= (int)CampusAction.LewdReward;
        bool manualReply = playerResponse.HasValue || asker.IsPlayer && !CampusSocialRules.AdditionalFlag("pc_auto_mode");
        bool usesAffectionFamily = isRequestAction || action is >= (int)CampusAction.Caress and <= (int)CampusAction.InviteToEncounter;
        bool highestLove = usesAffectionFamily && IsHighestLove(recipient, initiator);
        bool initiatorHasLover = asker.HasLover(recipient) || HasOtherLover(initiator, recipient);
        bool pendingMeeting = recipientHasPendingMeeting || responder.Status.HasMeetings;
        bool recipientHasOtherLover = HasOtherLover(recipient, initiator);
        bool receivedReprimand = HasDailyAcceptedReceived(recipient, (int)CampusAction.Reprimand);
        bool receivedFriendlinessAdvice = HasDailyAcceptedReceived(recipient, (int)CampusAction.EncourageFriendliness);
        int ambienceRow = ResponseAmbienceFactorRow();
        int responseScore = action == (int)CampusAction.GustOfWind ? 0 : _conflictRules!.Score(
            action,
            asker,
            responder,
            towardAsker,
            prior,
            ordinaryFollowRoom ?? initiatorDestination,
            pendingMeeting,
            ordinaryFollowRoom.HasValue || destinationUnoccupied,
            priorForcedAcceptance,
            highestLove,
            recipientHasOtherLover,
            initiatorHasLover,
            receivedReprimand,
            receivedFriendlinessAdvice,
            witnessedFight,
            conversationRoom,
            cycleDay,
            roomOccupants,
            hasEncounterWitness,
            ambienceRow,
            period,
            details?.Weekday ?? DayOfWeek.Monday,
            AiActivity(initiator).PartnerSeat);
        if (responseScore != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
        {
            responseScore = ForcedPlayerResponseChance;
        }

        var rules = _rules!;
        int response = playerResponse ?? (int)CampusResponse.Refused;
        if (playerResponse is null)
        {
            int roll = draw() % ResponseLotterySize;
            if (responseScore > 0 && roll <= responseScore)
            {
                response = (int)CampusResponse.Accepted;
                if (!followerCrossing && responseScore < GuaranteedResponseChance && responder.HasTrait(PardonTraitIndex))
                {
                    int ignoreDraw = draw();
                    if (rules.Ignores(action, ignoreDraw))
                    {
                        response = (int)CampusResponse.Pardon;
                    }
                }
            }
        }

        // 587EA0 sets the internal answer action to Follow Me, leaving the initiator's activity action intact.
        var replyAction = (CampusAction)(followerCrossing ? AiActivity(initiator).ActionId : action);
        var reply = playerResponse.HasValue ? null : Modules?.DispatchNpcResponse(new(replyAction, initiator, recipient, subject), response, responseScore, draw);
        if (reply is not null)
        {
            response = reply.EffectiveResponse;
            responseScore = reply.EffectiveChance;
        }

        if (playerResponse.HasValue)
        {
            RecordOutcome();
        }

        int relationshipRow = CurrentEffects().Relationship;
        var outcome = new CampusSocialOutcome(
            action,
            initiator,
            recipient,
            response,
            responseScore,
            relationshipRow,
            subject);
        if (playerResponse.HasValue)
        {
            beforeEffects?.Invoke(outcome);
        }

        if (playerResponse.HasValue)
        {
            //458D70's incoming manual reply owns the recipient update first.
            Relationship(
                responder,
                asker,
                towardAsker,
                RecipientRelationshipBlock);
            Relationship(
                asker,
                responder,
                towardResponder,
                InitiatorRelationshipBlock);
            Mood(responder, RecipientMoodBlock);
            Mood(asker, InitiatorMoodBlock);
        }
        else
        {
            Relationship(
                asker,
                responder,
                towardResponder,
                InitiatorRelationshipBlock);
            Relationship(
                responder,
                asker,
                towardAsker,
                RecipientRelationshipBlock);
            Mood(asker, InitiatorMoodBlock);
            Mood(responder, RecipientMoodBlock);
        }

        if (followerCrossing)
            Modules?.DispatchNpcAfterResponse(recipient, reply, draw);

        if (!playerResponse.HasValue)
        {
            //45B360 selects the sender's reply after587C00 effects and before
            //455760 histories. NPC low-talk selection uses this same phase.
            beforeEffects?.Invoke(outcome);
        }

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
            asker.RecordEvent(4, 0, recipient);
            responder.RecordEvent(4, 0, initiator);
        }

        if (action == (int)CampusAction.AskAboutSexWithSomeone && response == (int)CampusResponse.Accepted)
        {
            asker.RecordConversationConcern(recipient, subject);
        }

        if (action == (int)CampusAction.Insult && !responder.HasTrait(InsultOpinionExemptionTrait))
        {
            responder.SetOpinion(initiator, 0x47, true); // 0x520EF0
            asker.RefreshContactHistory(recipient);
        }

        responder.RefreshContactHistory(initiator);
        responder.RefreshGrievance(initiator);
        RefreshAcceptedAgreementOpinions(asker, responder, response);
        if (action == (int)CampusAction.Fight && response == (int)CampusResponse.Accepted)
        {
            _pendingFights.Add(outcome);
        }

        if (action is (int)CampusAction.ForceEncounter or (int)CampusAction.InviteToEncounter && response == (int)CampusResponse.Accepted)
        {
            _pendingEncounters.Add(outcome);
        }

        Modules?.DispatchNpcAfterResponse(recipient, reply, draw);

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
                asker.Status.RecordEncounterAgreement(
                    recipient,
                    outgoing: true,
                    cycleDay,
                    period);
                responder.Status.RecordEncounterAgreement(
                    initiator,
                    outgoing: false,
                    cycleDay,
                    period);
            }
            // 0x455760 stores the Ignore request and the common conflict result before advancing action tallies.
            if (action == (int)CampusAction.AskToIgnore && subject is { } ignoredSeat)
            {
                asker.RecordEvent(
                    65,
                    response,
                    initiator,
                    recipient,
                    ignoredSeat);
                responder.RecordEvent(
                    65,
                    response,
                    initiator,
                    recipient,
                    ignoredSeat);
            }

            if (action is >= (int)CampusAction.AskToIgnore and <= (int)CampusAction.ForceEncounter)
            {
                int acceptanceValue = response == (int)CampusResponse.Accepted ? 1 : 0;
                //455760 reads this qualifier at the route's history phase: before
                //manual effects, after automatic effects. Only Value is saved.
                int nonLovedAcceptance = acceptanceValue != 0 && towardResponder.Levels[0] != 0 ? 1 : 0;
                asker.Status.RecordRuntimeEvent(
                    66,
                    acceptanceValue,
                    nonLovedAcceptance,
                    initiator,
                    recipient);
                responder.Status.RecordRuntimeEvent(
                    66,
                    acceptanceValue,
                    nonLovedAcceptance,
                    initiator,
                    recipient);
            }

            if (response == (int)CampusResponse.Accepted && action == (int)CampusAction.MeetLater && meetingRoom is { } room)
            {
                int savedAction = displacedCommand?.Action ?? MeetingSavedAction(asker, playerResponse);
                asker.Status.RecordMeeting(
                    recipient,
                    room,
                    sent: true,
                    displacedCommand?.Group ?? actionGroupIndex,
                    savedAction: savedAction,
                    aboutSeat: displacedCommand?.AboutSeat ?? -1);
                responder.Status.RecordMeeting(initiator, room, sent: false);
            }

            if (response == (int)CampusResponse.Accepted && action is (int)CampusAction.Kiss or (int)CampusAction.RequestKiss && !playerResponse.HasValue)
            {
                asker.RecordEvent(4, 0, recipient);
                responder.RecordEvent(4, 0, initiator);
            }

            if (response == (int)CampusResponse.Accepted && action == (int)CampusAction.Touch)
            {
                asker.RecordEvent(5, 0, recipient);
            }

            if (response == (int)CampusResponse.Refused && action == (int)CampusAction.InviteToEncounter)
            {
                asker.RecordEvent(
                    72,
                    0,
                    recipient,
                    initiator);
                responder.RecordEvent(
                    72,
                    0,
                    recipient,
                    initiator);
            }

            if (response == (int)CampusResponse.Pardon)
            {
                responder.RecordEvent(71, 1, initiator);
            }

            asker.Status.RecordAction(
                recipient,
                action,
                response,
                sent: true);
            responder.Status.RecordAction(
                initiator,
                action,
                response,
                sent: false);
            _recent[conversationKey] = _recent.GetValueOrDefault(conversationKey).Add(response);
            _daily[conversationKey] = _daily.GetValueOrDefault(conversationKey).Add(response);
        }

        bool RepeatedRefusal()
        {
            uint attempts = _recent.GetValueOrDefault(conversationKey).Total;

            return response == (int)CampusResponse.Refused && action != (int)CampusAction.LewdReward && (usesAffectionFamily || action is (int)CampusAction.GoAway or (int)CampusAction.MeetLater or (int)CampusAction.GustOfWind) && unchecked(attempts + 1) >= RepeatedAttemptBoundary;
        }

        CampusConflictEffects CurrentEffects()
        {
            var attempts = _recent.GetValueOrDefault(conversationKey);
            bool repeated = RepeatedRefusal();
            bool acceptedPreviously = attempts.Acceptances != 0;
            bool refusedThisPeriod = attempts.Refusals != 0;

            return CampusConflictRules.Effects(
                action,
                response,
                repeated,
                asker,
                responder,
                towardAsker,
                acceptedPreviously,
                cycleDay,
                roomOccupants,
                initiatorHasLover,
                refusedThisPeriod);
        }

        void Relationship(
            Actor owner,
            Actor other,
            CampusSocialRelation relation,
            int block)
        {
            if (action == (int)CampusAction.AskAboutSexWithSomeone && response != (int)CampusResponse.Pardon)
            {
                var about = _actors[subject!.Value];
                var aboutRelation = _relationships[(owner.Seat, about.Seat)];
                rules.ApplyAboutRelationship(
                    action,
                    response,
                    owner == asker,
                    false,
                    owner,
                    other,
                    about,
                    relation,
                    aboutRelation,
                    draw);

                return;
            }

            int effectRow = CurrentEffects().Relationship;
            if (effectRow >= 0)
            {
                rules.ApplyRelationship(
                    effectRow,
                    block,
                    owner,
                    other,
                    relation,
                    draw);
            }
        }

        void Mood(Actor owner, int block)
        {
            if (action == (int)CampusAction.AskAboutSexWithSomeone && response != (int)CampusResponse.Pardon)
            {
                var sourceActor = owner == asker ? responder : asker;
                var relation = _relationships[(owner.Seat, sourceActor.Seat)];
                var aboutRelation = _relationships[(owner.Seat, subject!.Value)];
                rules.ApplyAboutMood(
                    action,
                    response,
                    owner == asker,
                    false,
                    owner,
                    sourceActor,
                    relation,
                    aboutRelation,
                    draw);

                return;
            }

            if (RepeatedRefusal())
            {
                responder.RecordEvent(69, 0, initiator);
            }

            int effectRow = CurrentEffects().MoodRow;
            if (effectRow >= 0)
            {
                var sourceActor = responder;
                if (owner == responder)
                {
                    sourceActor = asker;
                }

                rules.ApplyMood(
                    effectRow,
                    block,
                    owner,
                    draw,
                    sourceActor);
            }
        }
    }

    internal CampusEncounterRequest? GetEncounterRequest(CampusSocialOutcome outcome, int encounterRoom)
    {
        if (!_pendingEncounters.Remove(outcome) ||
            !_actors.TryGetValue(outcome.InitiatorSeat, out var initiator) ||
            !_actors.TryGetValue(outcome.RecipientSeat, out var recipient))
        {
            return null;
        }

        // 0x45BC80 finalizes the accepted conversation and consumes a matching prior agreement.
        var route = CampusEncounterRoute.Invitation;
        bool manualPair = (initiator.IsPlayer || recipient.IsPlayer) && !CampusSocialRules.AdditionalFlag("pc_auto_mode");
        bool outgoingManualInvitation = manualPair && initiator.IsPlayer && outcome.Action == (int)CampusAction.InviteToEncounter;
        if (outcome.Action == (int)CampusAction.ForceEncounter)
        {
            route = RelationshipLevel(recipient.Seat, initiator.Seat, 0) == 0
                ? CampusEncounterRoute.ForcedByLovedOne : CampusEncounterRoute.Forced;
        }
        else if (outgoingManualInvitation && initiator.Status.EncounterAgreement(0, recipient.Seat) is > 0)
        {
            ConsumeEncounterAgreements(initiator.Seat, recipient.Seat);
            route = CampusEncounterRoute.SavedAgreement;
        }

        if (outcome.Action == (int)CampusAction.StudyAtHomeWithEncounter)
        {
            route = CampusEncounterRoute.HomeStudy;
        }
        else if (outcome.Action == (int)CampusAction.LewdReward)
        {
            route = CampusEncounterRoute.SavedAgreement;
        }

        return new(
            outcome.Action,
            initiator.Seat,
            recipient.Seat,
            encounterRoom,
            route,
            ReplyFlags: outcome.ReplyFlags);

    }

    internal void ConsumeEncounterAgreements(int initiator, int recipient)
    {
        var asker = _actors[initiator];
        var responder = _actors[recipient];
        asker.Status.ConsumeEncounterAgreements(recipient);
        responder.Status.ConsumeEncounterAgreements(initiator);
        RefreshAgreementOpinion(asker, recipient);
        RefreshAgreementOpinion(responder, initiator);
    }

    private static void RefreshAgreementOpinion(Actor actor, int counterpartSeat)
    {
        if (!actor.HasOpinion(counterpartSeat))
        {
            return;
        }

        bool hasAgreement = actor.Status.EncounterAgreement(0, counterpartSeat) is not null || actor.Status.EncounterAgreement(1, counterpartSeat) is not null;
        actor.SetOpinion(counterpartSeat, 0x3f, hasAgreement);
    }

    internal bool IsHighestLove(int ownerSeat, int targetSeat)
    {
        var relationshipKey = (ownerSeat, targetSeat);

        return _relationships.TryGetValue(relationshipKey, out var relation) && relation.Levels[0] == 0 &&
        !_relationships.Any(
            entry => entry.Key.OwnerSeat == ownerSeat && entry.Value.Levels[0] == 0 &&
            entry.Value.Counts[0] > relation.Counts[0]) &&
        // 545850/545960 derive the strongest-Love list from retained relationship
        // entries, including self and absent seats. Live entries replace their
        // saved snapshot so relationship changes take effect immediately.
        !_actors[ownerSeat].SavedLoveRelationships.Any(
            savedRelationship =>
            {
                if (savedRelationship.Level != 0)

                    return false;

                var savedKey = (ownerSeat, savedRelationship.Seat);

                return !_relationships.ContainsKey(savedKey) && savedRelationship.Count > relation.Counts[0];
            });
    }

    internal bool HasNpcRoomReservation(int ownerSeat, int room)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && actor.Status.HasNpcRoomReservation(room);
    }

    internal int CycleRisk(int ownerSeat, int day)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) ? actor.CycleRisk(day) : 0;
    }

    internal CampusEncounterTargetState EncounterTargetState(int ownerSeat, int counterpartSeat)
    {
        if (!_actors.TryGetValue(ownerSeat, out var actor))
        {
            return default;
        }

        int daysLovers = actor.DaysLovers(counterpartSeat);
        int pairCount = actor.Status.PairEncounterCount(counterpartSeat);
        int contactCount = actor.Status.PairContactCount(counterpartSeat);
        int compatibility = actor.CompatibilityWith(counterpartSeat);
        byte? agreementFrom = actor.Status.EncounterAgreement(0, counterpartSeat);
        byte? agreementTo = actor.Status.EncounterAgreement(1, counterpartSeat);

        return new(
            daysLovers,
            pairCount,
            contactCount,
            compatibility,
            agreementFrom,
            agreementTo);
    }

    internal CampusActionRecord DailyConversation(int initiator, int recipient, int action)
    {
        var conversationKey = (initiator, recipient, action);

        return _daily.GetValueOrDefault(conversationKey);
    }

    internal sealed partial class Actor
    {
        private const int EncounterExperienceMask = 1;
        private const int EncounterExperienceCardOffset = 0x69f;
        private const int EncounterPreferenceCardOffset = 0x6d1;
        private const int ConflictEncounterCompatibilityOffset = 0x6e7;
        private const int CycleRiskCardOffset = 0x6d9;
        private const int CycleRiskDayCount = 14;
        private const int NoCycleRiskTrait = 36;
        private const int ConflictLoverRecordSize = 5;
        private const int ConflictLoverDayOffset = 1;
        private const int MaximumLoverDays = 16;
        internal bool HasEncounterExperience
        {
            get
            {
                return (_encounterExperience & EncounterExperienceMask) != 0 || EncounterCardFields[EncounterExperienceCardOffset] != 0;
            }
        }

        internal bool PrefersEncounterType
        {
            get
            {
                return Card[RosterCard.PreviewLength(Card) + EncounterPreferenceCardOffset] != 0;
            }
        }

        internal int CompatibilityWith(int counterpartSeat)
        {
            if ((uint)counterpartSeat >= GameSession.SeatCount)

                return 0;

            if (_encounterCompatibility.TryGetValue(counterpartSeat, out int changed))

                return changed;

            int compatibilityOffset = ConflictEncounterCompatibilityOffset + counterpartSeat * sizeof(int);
            var compatibilityBytes = EncounterCardFields[compatibilityOffset..];

            return BinaryPrimitives.ReadInt32LittleEndian(compatibilityBytes);
        }

        internal int CycleRisk(int cycleDay)
        {
            if (CampusSocialRules.AdditionalFlag("pregnancy_chance_enabled"))
            {
                return GameSettings.Instance!.GetValue("additional", "pregnancy_chance").AsInt32();
            }

            return HasTrait(NoCycleRiskTrait) ? 0 : Card[RosterCard.PreviewLength(Card) + CycleRiskCardOffset + (Math.Max(1, cycleDay) - 1) % CycleRiskDayCount];
        }

        internal int DaysLovers(int loverSeat)
        {
            return (uint)loverSeat >= GameSession.SeatCount ? 0 :
                _romanceLovers.TryGetValue(loverSeat, out var loverRecord) ? (byte)loverRecord.LoverDayWord :
                _clearedContacts.Contains(loverSeat) ? 0 : _lovers?[loverSeat * ConflictLoverRecordSize + ConflictLoverDayOffset] ?? 0;
        }

        internal void AdvanceLoverDays()
        {
            for (int loverSeat = 0; loverSeat < GameSession.SeatCount; loverSeat++)
            {
                if (!HasLover(loverSeat))
                {
                    continue;
                }

                int raw;
                if (_romanceLovers.TryGetValue(loverSeat, out var loverRecord))
                {
                    raw = loverRecord.LoverDayWord;
                }
                else
                {
                    int loverDayWordOffset = loverSeat * ConflictLoverRecordSize + ConflictLoverDayOffset;
                    var loverDayBytes = _lovers!.AsSpan(loverDayWordOffset);
                    raw = BinaryPrimitives.ReadInt32LittleEndian(loverDayBytes);
                }
                int incrementedDayCount = (raw & 0xff) + 1;
                int days = Math.Min(MaximumLoverDays, incrementedDayCount);
                _romanceLovers[loverSeat] = (true, (raw & ~0xff) | days);
            }
        }
    }

    internal bool HadAcceptedAction(int initiator, int recipient, int action)
    {
        return _actors.TryGetValue(recipient, out var actor) && actor.Status.ActionHistory(initiator, action, sent: false).Acceptances > 0;
    }

    internal int? CompleteFight(CampusSocialOutcome outcome, Func<int>? draw = null, int? predeterminedWinner = null)
    {
        if (!_pendingFights.Remove(outcome) ||
            !_actors.TryGetValue(outcome.InitiatorSeat, out var initiator) ||
            !_actors.TryGetValue(outcome.RecipientSeat, out var recipient) ||
            GetRules() is not { } rules || LoadActivityRelationships() is not { } rows)
        {
            return null;
        }

        draw ??= Draw;
        bool initiatorWon = predeterminedWinner is { } selected
            ? selected == initiator.Seat : CampusConflictRules.InitiatorWinsFight(
                initiator,
                recipient,
                draw);
        var winner = initiatorWon ? initiator : recipient;
        var loser = initiatorWon ? recipient : initiator;
        // 0x45CB40 invokes 0x543120 and 0x53DE00 for the participants in initiator order.
        ApplyResult(initiator, recipient, initiatorWon);
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor recipientResultOwner = recipient;
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor initiatorOpponent = initiator;
        bool recipientWon = !initiatorWon;
        ApplyResult(recipientResultOwner, initiatorOpponent, recipientWon);
        global::AAReborn.Gameplay.Class.Social.CampusSocialRules initiatorMoodRules = rules;
        int initiatorMoodRow = initiatorWon ? FightWinnerEffectRow : FightLoserEffectRow;
        initiatorMoodRules.ApplyTrainingMood(
            initiatorMoodRow,
            initiator,
            draw);
        global::AAReborn.Gameplay.Class.Social.CampusSocialRules recipientMoodRules = rules;
        int recipientMoodRow = initiatorWon ? FightLoserEffectRow : FightWinnerEffectRow;
        recipientMoodRules.ApplyTrainingMood(
            recipientMoodRow,
            recipient,
            draw);
        loser.SetOpinion(winner.Seat, 0x48, true);
        loser.RefreshGrievance(winner.Seat);
        int initiatorHistoryResult = initiatorWon ? 0 : 1;
        initiator.RecordEvent(
            30,
            initiatorHistoryResult,
            initiator.Seat,
            recipient.Seat);
        int recipientHistoryResult = initiatorWon ? 1 : 0;
        recipient.RecordEvent(
            30,
            recipientHistoryResult,
            initiator.Seat,
            recipient.Seat);
        winner.Status.IncrementFixedCounter(FightVictoryCounter);

        return winner.Seat;

        void ApplyResult(Actor owner, Actor other, bool won)
        {
            var effectPoints = rows[won ? FightWinnerEffectRow : FightLoserEffectRow];
            var relationship = _relationships[(owner.Seat, other.Seat)];
            rules.ApplyRelationshipValues(
                effectPoints,
                owner,
                other,
                relationship,
                draw);
        }
    }

    internal int FightStyle(int seat)
    {
        return _actors.TryGetValue(seat, out var actor) ? CampusConflictRules.FightStyle(actor) : 0;
    }

    internal int LiveVictoryCount(int seat)
    {
        return _actors.TryGetValue(seat, out var actor) ? actor.Status.FixedCounter(FightVictoryCounter) : 0;
    }

    internal int LiveClassesSkipped(int seat)
    {
        return _actors.TryGetValue(seat, out var actor) ? actor.Status.FixedCounter(ClassesSkippedCounter) : 0;
    }

    internal void RecordClassSkipped(int seat)
    {
        if (_actors.TryGetValue(seat, out var actor))
        {
            actor.Status.IncrementFixedCounter(ClassesSkippedCounter); // 0x51AF00 increments the native status at +0x1E0.
        }
    }

    internal IEnumerable<CampusPendingMeeting> PendingMeetings(int recipient)
    {
        return _actors.TryGetValue(recipient, out var actor)
            ? actor.Status.IncomingMeetings.Where(
                meeting => _actors.ContainsKey(meeting.Requester))
            : [];
    }

    internal void ClearPendingMeetings()
    {
        foreach (var actor in _actors.Values)
        {
            actor.Status.ClearMeetings();
        }
    }

    internal void RecordFollowTimeout(int follower, int leader)
    {
        if (_actors.TryGetValue(leader, out var actor))
        {
            actor.RecordEvent(67, 0, follower); // 0x570170 records the departing follower on the leader.
        }
    }
}
