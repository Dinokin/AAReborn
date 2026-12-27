using AAReborn.AssetLoading;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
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

    //5745E0 uses common contact eligibility for39..43.470E10 widget visibility
    //does not constrain the native NPC operation selected by PPX coefficients.
    internal bool CanResolveNpcRomance(int action, int initiator, int recipient, int conversationRoom) => action is >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp && initiator != recipient && _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient) && (action != (int)CampusAction.RecruitToClub || conversationRoom >= 0) && !HasAcceptedIgnoreRequest(recipient, initiator) && GetRomanceRules() is not null && GetRules() is not null;

    internal CampusSocialOutcome? ResolveNpcRomance(int action, int initiator, int recipient, ClassData details, int conversationRoom, Func<int> draw, Action<CampusSocialOutcome>? beforeEffects = null)
    {
        if (!CanResolveNpcRomance(action, initiator, recipient, conversationRoom))
            return null;

        RecordPublicPairContact(_actors[initiator], _actors[recipient]);

        return ResolveRomanceCore(action, initiator, recipient, details, conversationRoom, draw, outcome =>
        {
            beforeEffects?.Invoke(outcome);
            RecordPublicPairContact(_actors[initiator], _actors[recipient]);
        }, null, true);
    }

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
        private const int MaximumLoverDays = 16;

        internal int DaysLovers(int loverSeat) => (uint)loverSeat < GameSession.SeatCount ? unchecked((byte)ReadLoverProgress(loverSeat).DayWord) : 0;

        internal void AdvanceLoverDays()
        {
            for (var loverSeat = 0; loverSeat < GameSession.SeatCount; loverSeat++)
            {
                if (!HasLover(loverSeat))
                    continue;

                int raw = ReadLoverProgress(loverSeat).DayWord;
                int incrementedDayCount = (raw & 0xff) + 1;
                int days = Math.Min(MaximumLoverDays, incrementedDayCount);
                _lovers[loverSeat] = new LoverProgress(1, (raw & ~0xff) | days);
            }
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