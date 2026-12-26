using AAReborn.AssetLoading;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int PromisedDateAction = 103;
    private const int PromisedDateRelationshipRow = 35;
    private const int PromisedDateMoodRow = 36;
    private const int RomanceJoinedCounter = 0;
    private const int RomanceRejectedCounter = 1;
    private bool _loadedRomance;
    private CampusRomanceRules? _romance;

    internal bool CanResolveRomance(int actionId, int initiator, int recipient, ClassData details, int roomId) => initiator != recipient && _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient) && (actionId != (int)CampusAction.RecruitToClub || roomId >= 0) && IsRomanceChoiceVisible(actionId, initiator, recipient, details.Weekday) && GetRomanceRules() is not null && GetRules() is not null;

    // 470E10 hides the second romance widget (date invitation) on Sunday.
    internal bool IsRomanceChoiceVisible(int actionId, int initiator, int recipient, DayOfWeek weekday)
    {
        return actionId switch
        {
            (int)CampusAction.RecruitToClub or (int)CampusAction.Confess => true,
            (int)CampusAction.InviteOnDate => weekday != DayOfWeek.Sunday,
            (int)CampusAction.AskToBeLovers => !HasLover(initiator, recipient),
            (int)CampusAction.BreakUp => HasLover(initiator, recipient),
            _ => false
        };
    }

    internal CampusSocialOutcome? ResolveRomance(int actionId, int initiator, int recipient, ClassData details, int roomId, Func<int>? draw = null, Action<CampusSocialOutcome>? beforeEffects = null, int? playerResponseOverride = null) => ResolveRomanceCore(actionId, initiator, recipient, details, roomId, draw, beforeEffects, playerResponseOverride, playerResponseOverride.HasValue);

    private CampusSocialOutcome? ResolveRomanceCore(int actionId, int initiator, int recipient, ClassData details, int roomId, Func<int>? draw, Action<CampusSocialOutcome>? beforeEffects, int? playerResponseOverride, bool nativeNpc)
    {
        bool canResolve;

        if (nativeNpc)
            canResolve = CanResolveNpcRomance(actionId, initiator, recipient, roomId);
        else
            canResolve = CanResolveRomance(actionId, initiator, recipient, details, roomId);

        bool invalidPlayerResponseOverride = playerResponseOverride.HasValue && (recipient != _playerSeat || playerResponseOverride is < (int)CampusResponse.Refused or > (int)CampusResponse.Pardon);

        if (!canResolve || invalidPlayerResponseOverride)
            return null;

        draw ??= CampusRandom.Draw;
        Actor asker = _actors[initiator];
        Actor responder = _actors[recipient];
        CampusSocialRelation towardAsker = _relationships[(recipient, initiator)];
        CampusSocialRelation towardResponder = _relationships[(initiator, recipient)];
        (int initiator, int recipient, int actionId) romanceHistoryKey = (initiator, recipient, actionId);
        CampusActionRecord prior = _recent.GetValueOrDefault(romanceHistoryKey);
        CampusRomanceRules.Context responseContext = RomanceContext(asker, responder, details, roomId);
        int score = _romance!.Score(actionId, asker, responder, towardAsker, prior, responseContext);

        if (score != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            score = ForcedPlayerResponseChance;

        CampusSocialRules rules = GetRules()!;
        int response = playerResponseOverride ?? RollResponse();
        AauNpcReplyContext? moduleReply = playerResponseOverride is null && Modules is { WatchesNpcReply: true } modules ? modules.BeforeNpcReply(recipient, new AauNpcReplyContext(initiator, actionId, response, score), draw) : null;

        if (moduleReply is not null)
        {
            if (!ModuleReplyParticipantsCurrent(asker, responder))
                return null;

            response = moduleReply.Response;
            score = moduleReply.Chance;
        }

        if (playerResponseOverride.HasValue)
            RecordOutcome();

        int relationshipEffectRow = EffectRow();
        var outcome = new CampusSocialOutcome(actionId, initiator, recipient, response, score, relationshipEffectRow);

        if (playerResponseOverride.HasValue)
        {
            beforeEffects?.Invoke(outcome);
            RefreshRomanceOpinionOutcome(outcome);
        }

        ReplyOrder effects = OrderReplyEffects(playerResponseOverride.HasValue, new ReplySide(asker, towardResponder, InitiatorRelationshipBlock, InitiatorMoodBlock), new ReplySide(responder, towardAsker, RecipientRelationshipBlock, RecipientMoodBlock));
        Relationship(effects.First.Owner, effects.Second.Owner, effects.First.Relation, effects.First.RelationshipBlock);
        Relationship(effects.Second.Owner, effects.First.Owner, effects.Second.Relation, effects.Second.RelationshipBlock);
        Mood(effects.First.Owner, effects.First.MoodBlock);
        Mood(effects.Second.Owner, effects.Second.MoodBlock);

        if (moduleReply is not null)
        {
            CompleteModuleNpcReply(recipient, moduleReply, draw);

            if (!ModuleReplyParticipantsCurrent(asker, responder))
                return null;
        }

        if (!playerResponseOverride.HasValue)
            beforeEffects?.Invoke(outcome);

        if (!playerResponseOverride.HasValue)
        {
            RecordOutcome();
            RefreshRomanceOpinionOutcome(outcome);
        }

        asker.RefreshContactHistory(recipient);
        responder.RefreshContactHistory(initiator);
        responder.RefreshGrievance(initiator);
        RefreshAcceptedAgreementOpinions(asker, responder, response);

        return outcome;

        int RollResponse()
        {
            int roll = draw() % ResponseLotterySize;

            if (score <= 0 || roll > score)
                return (int)CampusResponse.Refused;

            if (score < GuaranteedResponseChance && responder.HasTrait(PardonTraitIndex))
            {
                int ignoreDraw = draw();

                if (rules.Ignores(actionId, ignoreDraw))
                    return (int)CampusResponse.Pardon;
            }

            return (int)CampusResponse.Accepted;
        }

        bool RepeatedRefusal()
        {
            uint attempts = _recent.GetValueOrDefault(romanceHistoryKey).Total;

            return response == (int)CampusResponse.Refused && unchecked(attempts + 1) >= RepeatedAttemptBoundary;
        }

        int EffectRow()
        {
            if (response == (int)CampusResponse.Pardon)
                return PardonRelationshipRow;

            if (RepeatedRefusal())
                return RepeatedRelationshipRow;

            return CampusRomanceRules.EffectRow(actionId, response, asker, responder, towardAsker, responseContext.InitiatorHasLover);
        }

        void Relationship(Actor relationshipOwner, Actor relationshipTarget, CampusSocialRelation relation, int block)
        {
            int relationshipRow = EffectRow();
            rules.ApplyRelationship(relationshipRow, block, relationshipOwner, relationshipTarget, relation, draw);
        }

        void Mood(Actor moodOwner, int block)
        {
            if (RepeatedRefusal())
                responder.Status.RecordEvent(69, 0, initiator);

            int moodRow = EffectRow() + RomanceMoodRowOffset;
            Actor moodSourceActor = responder;

            if (moodOwner == responder)
                moodSourceActor = asker;

            rules.ApplyMood(moodRow, block, moodOwner, draw, moodSourceActor);
        }

        void RecordOutcome()
        {
            //458D70 records and tallies a manual reply before selectors read
            //the transient action counters;587C00 does so after its effects.
            ApplyRomanceOutcome(actionId, response, asker, responder);

            if (response == (int)CampusResponse.Pardon)
                responder.Status.RecordEvent(71, 1, initiator);

            RecordPairAction(asker, responder, actionId, response);
        }
    }


    internal int? RomanceCounter(int ownerSeat, int counterIndex) => _actors.TryGetValue(ownerSeat, out Actor? actor) ? actor.Status.RomanceCounter(counterIndex) : null;

    internal bool HasDatePromise(int ownerSeat, int partnerSeat) => _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.DatePartners.Contains(partnerSeat);

    internal bool HasDatePromiseOnlyWithOthers(int ownerSeat, int excludedPartnerSeat) => !HasDatePromise(ownerSeat, excludedPartnerSeat) && _actors.TryGetValue(ownerSeat, out Actor? actor) && actor.Status.DatePartners.Any();

    internal bool IsFormerLover(int ownerSeat, int formerPartnerSeat)
    {
        return _actors.TryGetValue(ownerSeat, out Actor? actor) &&
            !actor.HasLover(formerPartnerSeat) &&
            actor.Status.Events(6).Any(breakupEvent =>
            {
                var formerPartnerSeatByte = (byte)formerPartnerSeat;

                return breakupEvent.Seats.Contains(formerPartnerSeatByte);
            });
    }

    internal bool HateDominates(int ownerSeat, int targetSeat) => _relationships.TryGetValue((ownerSeat, targetSeat), out CampusSocialRelation? relation) && relation.Dominates(HateRelationshipAxis);

    private void SettleSundayDateEffects(Actor asker, IReadOnlySet<int> present, Func<int> draw)
    {
        const int missedDateRelationshipRow = 2;
        const int missedDateOwnerMoodRow = 9;
        const int missedDateRecipientMoodRow = 24;
        const int promisedDateLotterySize = 2;
        const int promisedDateCompletionLotteryValue = 0;

        if (asker.Status.OutgoingDates.Count == 0 && asker.Status.IncomingDates.Count == 0)
            return;

        CampusSocialRules? rules = GetRules();

        if (!asker.IsPlayer)
            foreach (int promisedPartnerSeat in asker.Status.OutgoingDates.ToArray())
            {
                if (promisedPartnerSeat != _playerSeat && draw() % promisedDateLotterySize == promisedDateCompletionLotteryValue && present.Contains(promisedPartnerSeat))
                    CompletePromisedDate(asker.Seat, promisedPartnerSeat, draw);
            }

        float[][]? table = ReadActivityTable(MeetingRelationshipTable, MeetingRelationshipTableRows, MeetingRelationshipTableColumns);
        int[]? missedDatePoints = table?[missedDateRelationshipRow].Select(ConvertMeetingRelationshipPoint).ToArray();

        bool? hasMissedDatePoints = null;

        foreach (int missedOutgoingPartnerSeat in asker.Status.OutgoingDates)
        {
            if (missedOutgoingPartnerSeat == asker.Seat || !present.Contains(missedOutgoingPartnerSeat) || !_actors.TryGetValue(missedOutgoingPartnerSeat, out Actor? responder))
                continue;

            ApplyPeriodSpecialMood(asker, responder, missedDateOwnerMoodRow, draw);

            if (rules is not null && missedDatePoints is not null && (hasMissedDatePoints ??= missedDatePoints.Sum() != 0))
            {
                CampusSocialRelation relation = _relationships[(asker.Seat, missedOutgoingPartnerSeat)];
                rules.ApplyRelationshipValues(missedDatePoints, asker, responder, relation, draw, requireTransformedSum: false);
            }

            ApplyPeriodSpecialMood(responder, asker, missedDateRecipientMoodRow, draw);
        }

        foreach (int missedIncomingPartnerSeat in asker.Status.IncomingDates)
        {
            if (missedIncomingPartnerSeat != asker.Seat && present.Contains(missedIncomingPartnerSeat) && _actors.ContainsKey(missedIncomingPartnerSeat))
                asker.RecordMissedDateOpinion(missedIncomingPartnerSeat);
        }
    }

    private static void FinishSundayDateHistory(Actor dateOwner)
    {
        const int missedDateEvent = 22;
        const int missedDateValue = 0;

        //519D30 records all remaining outgoing dates after effects, then clears
        //both date vectors. Its caller ages the new history after this phase.
        foreach (int missedPartnerSeat in dateOwner.Status.OutgoingDates)
            dateOwner.Status.RecordEvent(missedDateEvent, missedDateValue, dateOwner.Seat, missedPartnerSeat);

        dateOwner.Status.ClearDates();
    }

    internal int? CompletePromisedDate(int initiator, int recipient, Func<int>? draw = null)
    {
        if (initiator == recipient || !_actors.TryGetValue(initiator, out Actor? asker) || !_actors.TryGetValue(recipient, out Actor? responder) || !HasDatePromise(initiator, recipient))
            return null;

        draw ??= CampusRandom.Draw;
        Actor[] attendees = [responder];
        int? activityOutcome = ApplyActivityOutcome(PromisedDateAction, GroupTrainingModeCount, asker, attendees, draw, null);

        if (activityOutcome is not { } activityOutcomeTier)
            return null;

        // 568910 commits date history, deletes the promises, and dispatches 545140 and 53DF80.
        int[] seats = [initiator, recipient];

        foreach (Actor actor in new[]
        {
            asker, responder
        })
        {
            actor.Status.RecordEvent(20, activityOutcomeTier, seats);

            if (activityOutcomeTier == GroupBestOutcome)
                actor.Status.RecordEvent(21, 0, seats);
        }

        asker.Status.RemoveDate(recipient);
        responder.Status.RemoveDate(initiator);

        if (GetRules() is { } rules)
        {
            if (LoadActivityRelationships() is { } rows)
            {
                int[] points = rows[PromisedDateRelationshipRow + activityOutcomeTier];
                CampusSocialRelation towardAsker = _relationships[(recipient, initiator)];
                rules.ApplyRelationshipValues(points, responder, asker, towardAsker, draw);
                CampusSocialRelation towardResponder = _relationships[(initiator, recipient)];
                rules.ApplyRelationshipValues(points, asker, responder, towardResponder, draw);
            }

            int recipientMoodRow = PromisedDateMoodRow + activityOutcomeTier;
            rules.ApplyTrainingMood(recipientMoodRow, responder, draw);
            int initiatorMoodRow = PromisedDateMoodRow + activityOutcomeTier;
            rules.ApplyTrainingMood(initiatorMoodRow, asker, draw);
        }

        return activityOutcomeTier;
    }

    private CampusRomanceRules.Context RomanceContext(Actor asker, Actor responder, ClassData details, int roomId)
    {
        bool topLove = IsHighestLove(responder.Seat, asker.Seat);
        var recipientHasNoClubmates = true;
        var recipientHasMutuallyNeutralClubmate = false;
        var recipientHasMutuallyHostileClubmate = false;

        foreach (Actor peer in _actors.Values)
        {
            if (peer.Seat == responder.Seat || peer.Club != responder.Club)
                continue;

            recipientHasNoClubmates = false;

            if (!recipientHasMutuallyNeutralClubmate)
                recipientHasMutuallyNeutralClubmate = Neutral(responder.Seat, peer.Seat) && Neutral(peer.Seat, responder.Seat);

            if (!recipientHasMutuallyHostileClubmate)
                recipientHasMutuallyHostileClubmate = Hostile(responder.Seat, peer.Seat) && Hostile(peer.Seat, responder.Seat);

            if (recipientHasMutuallyNeutralClubmate && recipientHasMutuallyHostileClubmate)
                break;
        }

        var initiatorIsDatePartner = false;
        var recipientHasOtherDatePartner = false;
        var recipientStronglyLovesOrLikesOtherDatePartner = false;

        foreach (int seat in responder.Status.DatePartners)
        {
            if (seat == asker.Seat)
            {
                initiatorIsDatePartner = true;
            }
            else
            {
                recipientHasOtherDatePartner = true;
                recipientStronglyLovesOrLikesOtherDatePartner |= RelationshipLevel(responder.Seat, seat, 0) == 0 || RelationshipLevel(responder.Seat, seat, 1) == 0;
            }

            if (initiatorIsDatePartner && recipientStronglyLovesOrLikesOtherDatePartner)
                break;
        }

        bool recipientHasFormalLover = _actors.Keys.Any(responder.HasLover);
        bool initiatorHasFormalLover = _actors.Keys.Any(asker.HasLover);
        bool inRecipientClubRoom = roomId == CampusSchedule.ClubRoomId(responder.Seat, details);

        return new CampusRomanceRules.Context(topLove, recipientHasNoClubmates, recipientHasMutuallyNeutralClubmate, recipientHasMutuallyHostileClubmate, initiatorIsDatePartner, recipientHasOtherDatePartner, recipientStronglyLovesOrLikesOtherDatePartner, recipientHasFormalLover, initiatorHasFormalLover, inRecipientClubRoom, details.CycleDay, details.Weekday);

        bool Neutral(int ownerSeat, int targetSeat) => RelationshipLevel(ownerSeat, targetSeat, 0) == 2 && RelationshipLevel(ownerSeat, targetSeat, 1) == 2;

        bool Hostile(int ownerSeat, int targetSeat) => RelationshipLevel(ownerSeat, targetSeat, 2) == 0 || RelationshipLevel(ownerSeat, targetSeat, 3) == 0;
    }

    internal static void RecordDate(Actor asker, Actor responder)
    {
        asker.Status.AddDate(responder.Seat, true);
        responder.Status.AddDate(asker.Seat, false);
    }

    // 455760 records the ordinary outcomes, and 45B360 updates club membership after recruitment.
    private static void ApplyRomanceOutcome(int actionId, int response, Actor asker, Actor responder)
    {
        switch (actionId)
        {
            case (int)CampusAction.RecruitToClub when response == (int)CampusResponse.Accepted:
                responder.Club = asker.Club;

                break;
            case (int)CampusAction.InviteOnDate when response == (int)CampusResponse.Accepted:
                RecordDate(asker, responder);

                break;
            case (int)CampusAction.AskToBeLovers:
                ApplyLoverResponse(response, asker, responder);

                break;
            case (int)CampusAction.BreakUp when response == (int)CampusResponse.Accepted:
                EndRomance(asker, responder);

                break;
            case (int)CampusAction.RecruitToClub:
            case (int)CampusAction.InviteOnDate:
            case (int)CampusAction.Confess:
            case (int)CampusAction.BreakUp:
                return;
            default:
                return;
        }

        static void ApplyLoverResponse(int response, Actor asker, Actor responder)
        {
            asker.Status.RecordEvent(73, response, asker.Seat, responder.Seat);
            responder.Status.RecordEvent(73, response, asker.Seat, responder.Seat);

            if (response == (int)CampusResponse.Accepted)
            {
                Join(asker, responder.Seat);
                Join(responder, asker.Seat);
            }
            else if (response == (int)CampusResponse.Refused)
            {
                asker.Status.IncrementRomanceCounter(RomanceRejectedCounter);
            }
        }

        static void EndRomance(Actor asker, Actor responder)
        {
            asker.Status.RecordEvent(6, 0, responder.Seat);
            responder.Status.RecordEvent(6, 0, asker.Seat);
            asker.SetRomanceLover(responder.Seat, false);
            responder.SetRomanceLover(asker.Seat, false);
            responder.Status.IncrementRomanceCounter(RomanceRejectedCounter);
        }

        static void Join(Actor actor, int partner)
        {
            // 51A240 looks for the partner in breakup history before incrementing this counter.
            if (!actor.Status.Events(6).Any(breakupEvent =>
            {
                var partnerSeatByte = (byte)partner;

                return breakupEvent.Seats.Contains(partnerSeatByte);
            }))
                actor.Status.IncrementRomanceCounter(RomanceJoinedCounter);

            actor.SetRomanceLover(partner, true);
        }
    }

    private CampusRomanceRules? GetRomanceRules()
    {
        if (!_loadedRomance)
        {
            _loadedRomance = true;

            try
            {
                _romance = CampusRomanceRules.Load(_read);
            }
            catch (Exception error) when (error is IOException or InvalidDataException)
            {
                var loadWarningMessage = $"Could not load the original romance response table. {error.Message}";
                Assets.Log?.Warn(loadWarningMessage);
            }
        }

        return _romance;
    }

    internal sealed partial class Actor
    {
        internal void RecordMissedDateOpinion(int missedPartnerSeat)
        {
            // 5215B0 sets the grievance source for the remaining incoming date.
            SetOpinion(missedPartnerSeat, 0x4b, true);
            RefreshGrievance(missedPartnerSeat);
        }

        internal void SetRomanceLover(int loverSeat, bool lover)
        {
            LoverProgress previous = ReadLoverProgress(loverSeat);
            _lovers[loverSeat] = lover ? new LoverProgress(1, previous.DayWord) : default;

            if (previous.Flag != 0 != lover)
                InvalidateActivityOpinion(loverSeat);
        }
    }
}