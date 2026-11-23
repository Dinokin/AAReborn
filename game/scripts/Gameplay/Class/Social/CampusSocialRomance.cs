using System.Buffers.Binary;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int PromisedDateAction = 103;
    private const int PromisedDateRelationshipRow = 35;
    private const int PromisedDateMoodRow = 36;
    private const int RomanceJoinedCounter = 0;
    private const int RomanceRejectedCounter = 1;
    private CampusRomanceRules? _romance;
    private bool _loadedRomance;

    internal bool CanResolveRomance(
        int actionId,
        int initiator,
        int recipient,
        ClassData details,
        int roomId)
    {
        return initiator != recipient && _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient) &&
            (actionId != (int)CampusAction.RecruitToClub || roomId >= 0) && IsRomanceChoiceVisible(
                actionId,
                initiator,
                recipient,
                details.Weekday) &&
            GetRomanceRules() is not null && GetRules() is not null;
    }

    // 470E10 hides the second romance widget (date invitation) on Sunday.
    internal bool IsRomanceChoiceVisible(
        int actionId,
        int initiator,
        int recipient,
        DayOfWeek weekday)
    {
        return actionId switch
        {
            (int)CampusAction.RecruitToClub or (int)CampusAction.Confess => true,
            (int)CampusAction.InviteOnDate => weekday != DayOfWeek.Sunday,
            (int)CampusAction.AskToBeLovers => !HasLover(initiator, recipient),
            (int)CampusAction.BreakUp => HasLover(initiator, recipient),
            _ => false,
        };
    }

    internal CampusSocialOutcome? ResolveRomance(
        int actionId,
        int initiator,
        int recipient,
        ClassData details,
        int roomId,
        Func<int>? draw = null,
        Action<CampusSocialOutcome>? beforeEffects = null,
        int? playerResponseOverride = null)
    {
        return ResolveRomanceCore(
            actionId,
            initiator,
            recipient,
            details,
            roomId,
            draw,
            beforeEffects,
            playerResponseOverride,
            nativeNpc: playerResponseOverride.HasValue);
    }

    private CampusSocialOutcome? ResolveRomanceCore(
        int actionId,
        int initiator,
        int recipient,
        ClassData details,
        int roomId,
        Func<int>? draw,
        Action<CampusSocialOutcome>? beforeEffects,
        int? playerResponseOverride,
        bool nativeNpc)
    {
        bool canResolve;
        if (nativeNpc)
        {
            canResolve = CanResolveNpcRomance(
                actionId,
                initiator,
                recipient,
                details,
                roomId);
        }
        else
        {
            canResolve = CanResolveRomance(
                actionId,
                initiator,
                recipient,
                details,
                roomId);
        }

        bool invalidPlayerResponseOverride = playerResponseOverride.HasValue && (recipient != _playerSeat || playerResponseOverride is < (int)CampusResponse.Refused or > (int)CampusResponse.Pardon);
        if (!canResolve || invalidPlayerResponseOverride)
        {
            return null;
        }

        draw ??= Draw;
        var asker = _actors[initiator];
        var responder = _actors[recipient];
        var towardAsker = _relationships[(recipient, initiator)];
        var towardResponder = _relationships[(initiator, recipient)];
        var romanceHistoryKey = (initiator, recipient, actionId);
        var prior = _recent.GetValueOrDefault(romanceHistoryKey);
        var responseContext = RomanceContext(
            asker,
            responder,
            details,
            roomId);
        int score = _romance!.Score(
            actionId,
            asker,
            responder,
            towardAsker,
            prior,
            responseContext);
        if (score != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
        {
            score = ForcedPlayerResponseChance;
        }

        var rules = GetRules()!;
        int response = playerResponseOverride ?? RollResponse();
        var reply = playerResponseOverride.HasValue ? null : Modules?.DispatchNpcResponse(new((CampusAction)actionId, initiator, recipient, null), response, score, draw);
        if (reply is not null)
        {
            response = reply.EffectiveResponse;
            score = reply.EffectiveChance;
        }

        if (playerResponseOverride.HasValue)
        {
            RecordOutcome();
        }

        int relationshipEffectRow = EffectRow();
        var outcome = new CampusSocialOutcome(
            actionId,
            initiator,
            recipient,
            response,
            score,
            relationshipEffectRow);
        if (playerResponseOverride.HasValue)
        {
            beforeEffects?.Invoke(outcome);
            RefreshRomanceOpinionOutcome(outcome);
        }

        if (playerResponseOverride.HasValue)
        {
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

        Modules?.DispatchNpcAfterResponse(recipient, reply, draw);

        if (!playerResponseOverride.HasValue)
        {
            beforeEffects?.Invoke(outcome);
        }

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
            {
                return (int)CampusResponse.Refused;
            }

            if (score < GuaranteedResponseChance && responder.HasTrait(PardonTraitIndex))
            {
                int ignoreDraw = draw();
                if (rules.Ignores(actionId, ignoreDraw))
                {
                    return (int)CampusResponse.Pardon;
                }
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
            {
                return PardonRelationshipRow;
            }

            if (RepeatedRefusal())
            {
                return RepeatedRelationshipRow;
            }

            return CampusRomanceRules.EffectRow(
                actionId,
                response,
                asker,
                responder,
                towardAsker,
                responseContext.InitiatorHasLover);
        }

        void Relationship(
            Actor relationshipOwner,
            Actor relationshipTarget,
            CampusSocialRelation relation,
            int block)
        {
            int relationshipRow = EffectRow();
            rules.ApplyRelationship(
                relationshipRow,
                block,
                relationshipOwner,
                relationshipTarget,
                relation,
                draw);
        }

        void Mood(Actor moodOwner, int block)
        {
            if (RepeatedRefusal())
            {
                responder.RecordEvent(69, 0, initiator);
            }

            int moodRow = EffectRow() + RomanceMoodRowOffset;
            var moodSourceActor = responder;
            if (moodOwner == responder)
            {
                moodSourceActor = asker;
            }

            rules.ApplyMood(
                moodRow,
                block,
                moodOwner,
                draw,
                moodSourceActor);
        }

        void RecordOutcome()
        {
            //458D70 records and tallies a manual reply before selectors read
            //the transient action counters;587C00 does so after its effects.
            ApplyRomanceOutcome(
                actionId,
                response,
                asker,
                responder);
            if (response == (int)CampusResponse.Pardon)
            {
                responder.RecordEvent(71, 1, initiator);
            }

            asker.Status.RecordAction(
                recipient,
                actionId,
                response,
                sent: true);
            responder.Status.RecordAction(
                initiator,
                actionId,
                response,
                sent: false);
            _recent[romanceHistoryKey] = _recent.GetValueOrDefault(romanceHistoryKey).Add(response);
            _daily[romanceHistoryKey] = _daily.GetValueOrDefault(romanceHistoryKey).Add(response);
        }
    }



    internal int? RomanceCounter(int ownerSeat, int counterIndex)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) ? actor.Status.RomanceCounter(counterIndex) : null;
    }

    internal bool HasDatePromise(int ownerSeat, int partnerSeat)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && actor.DatePartners.Contains(partnerSeat);
    }

    internal bool HasDatePromiseOnlyWithOthers(int ownerSeat, int excludedPartnerSeat)
    {
        return !HasDatePromise(ownerSeat, excludedPartnerSeat) &&
        _actors.TryGetValue(ownerSeat, out var actor) && actor.DatePartners.Any();
    }

    internal bool HasOutgoingDatePromise(int ownerSeat, int partnerSeat)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && actor.Status.OutgoingDates.Contains(partnerSeat);
    }

    internal bool IsFormerLover(int ownerSeat, int formerPartnerSeat)
    {
        return _actors.TryGetValue(ownerSeat, out var actor) && !actor.HasLover(formerPartnerSeat) &&
        actor.Events(6).Any(
            breakupEvent =>
            {
                byte formerPartnerSeatByte = (byte)formerPartnerSeat;

                return breakupEvent.Seats.Contains(formerPartnerSeatByte);
            });
    }

    internal bool IsDominantRelationship(int ownerSeat, int targetSeat, int relationshipAxis)
    {
        var relationshipKey = (ownerSeat, targetSeat);

        return _relationships.TryGetValue(relationshipKey, out var relation) && relation.Dominates(relationshipAxis);
    }

    // 55EF10 runs this settlement as Sunday changes to period 8.
    internal void SettleSundayDates(Func<int>? draw = null)
    {
        draw ??= Draw;
        var present = _actors.Keys.ToHashSet();

        foreach (var asker in _actors.Values)
        {
            SettleSundayDateEffects(
                asker,
                present,
                draw);
            FinishSundayDateHistory(asker);
        }
    }

    private void SettleSundayDateEffects(Actor asker, IReadOnlySet<int> present, Func<int> draw)
    {
        const int missedDateRelationshipRow = 2;
        const int missedDateOwnerMoodRow = 9;
        const int missedDateRecipientMoodRow = 24;
        const int promisedDateLotterySize = 2;
        const int promisedDateCompletionLotteryValue = 0;

        if (asker.Status.OutgoingDates.Count == 0 && asker.Status.IncomingDates.Count == 0)
        {
            return;
        }

        var rules = GetRules();

        if (!asker.IsPlayer)
        {
            foreach (int promisedPartnerSeat in asker.Status.OutgoingDates.ToArray())
            {
                if (promisedPartnerSeat != _playerSeat && draw() % promisedDateLotterySize == promisedDateCompletionLotteryValue && present.Contains(promisedPartnerSeat))
                {
                    CompletePromisedDate(
                        asker.Seat,
                        promisedPartnerSeat,
                        null,
                        draw);
                }
            }
        }

        var table = ReadActivityTable(MeetingRelationshipTable, MeetingRelationshipTableRows, MeetingRelationshipTableColumns);
        int[]? missedDatePoints = table?[missedDateRelationshipRow]
            .Select(
                ConvertMeetingRelationshipPoint)
            .ToArray();

        foreach (int missedOutgoingPartnerSeat in asker.Status.OutgoingDates)
        {
            if (missedOutgoingPartnerSeat == asker.Seat || !present.Contains(missedOutgoingPartnerSeat) || !_actors.TryGetValue(missedOutgoingPartnerSeat, out var responder))
            {
                continue;
            }

            ApplyPeriodSpecialMood(
                asker,
                responder,
                missedDateOwnerMoodRow,
                draw);
            if (rules is not null && missedDatePoints is not null && missedDatePoints.Sum() != 0)
            {
                var relation = _relationships[(asker.Seat, missedOutgoingPartnerSeat)];
                rules.ApplyRelationshipValues(
                    missedDatePoints,
                    asker,
                    responder,
                    relation,
                    draw,
                    requireTransformedSum: false);
            }

            ApplyPeriodSpecialMood(
                responder,
                asker,
                missedDateRecipientMoodRow,
                draw);
        }

        foreach (int missedIncomingPartnerSeat in asker.Status.IncomingDates)
        {
            if (missedIncomingPartnerSeat != asker.Seat && present.Contains(missedIncomingPartnerSeat) && _actors.ContainsKey(missedIncomingPartnerSeat))
            {
                asker.RecordMissedDateOpinion(missedIncomingPartnerSeat);
            }
        }
    }

    private static void FinishSundayDateHistory(Actor dateOwner)
    {
        const int missedDateEvent = 22;
        const int missedDateValue = 0;

        //519D30 records all remaining outgoing dates after effects, then clears
        //both date vectors. Its caller ages the new history after this phase.
        foreach (int missedPartnerSeat in dateOwner.Status.OutgoingDates)
        {
            dateOwner.RecordEvent(
                missedDateEvent,
                missedDateValue,
                dateOwner.Seat,
                missedPartnerSeat);
        }

        dateOwner.Status.ClearDates();
    }

    internal int? CompletePromisedDate(
        int initiator,
        int recipient,
        int? playerChoice,
        Func<int>? draw = null)
    {
        if (initiator == recipient || !_actors.TryGetValue(initiator, out var asker) ||
            !_actors.TryGetValue(recipient, out var responder) || !HasDatePromise(initiator, recipient))
        {
            return null;
        }

        draw ??= Draw;
        Actor[] attendees = [responder];
        int? activityOutcome = ApplyActivityOutcome(
            PromisedDateAction,
            GroupTrainingModeCount,
            asker,
            attendees,
            draw,
            playerChoice);
        if (activityOutcome is not { } activityOutcomeTier)
        {
            return null;
        }

        // 568910 commits date history, deletes the promises, and dispatches 545140 and 53DF80.
        int[] seats = [initiator, recipient];
        foreach (var actor in new[]
        {
            asker,
            responder
        })
        {
            actor.RecordEvent(20, activityOutcomeTier, seats);
            if (activityOutcomeTier == GroupBestOutcome)
            {
                actor.RecordEvent(21, 0, seats);
            }
        }
        asker.Status.RemoveDate(recipient);
        responder.Status.RemoveDate(initiator);
        if (GetRules() is { } rules)
        {
            if (LoadActivityRelationships() is { } rows)
            {
                var points = rows[PromisedDateRelationshipRow + activityOutcomeTier];
                var towardAsker = _relationships[(recipient, initiator)];
                rules.ApplyRelationshipValues(
                    points,
                    responder,
                    asker,
                    towardAsker,
                    draw);
                var towardResponder = _relationships[(initiator, recipient)];
                rules.ApplyRelationshipValues(
                    points,
                    asker,
                    responder,
                    towardResponder,
                    draw);
            }
            global::AAReborn.Gameplay.Class.Social.CampusSocialRules recipientMoodRules = rules;
            int recipientMoodRow = PromisedDateMoodRow + activityOutcomeTier;
            recipientMoodRules.ApplyTrainingMood(
                recipientMoodRow,
                responder,
                draw);
            global::AAReborn.Gameplay.Class.Social.CampusSocialRules initiatorMoodRules = rules;
            int initiatorMoodRow = PromisedDateMoodRow + activityOutcomeTier;
            initiatorMoodRules.ApplyTrainingMood(
                initiatorMoodRow,
                asker,
                draw);
        }

        return activityOutcomeTier;
    }

    private CampusRomanceRules.Context RomanceContext(
        Actor asker,
        Actor responder,
        ClassData details,
        int roomId)
    {
        var peers = _actors.Values.Where(
            actor => actor.Seat != responder.Seat && actor.Club == responder.Club).ToArray();
        var peersInDates = responder.DatePartners.Where(
            seat => seat != asker.Seat).ToArray();
        bool topLove = IsHighestLove(responder.Seat, asker.Seat);

        bool initiatorHasHighestRecipientLove = topLove;
        bool recipientHasNoClubmates = peers.Length == 0;
        bool recipientHasMutuallyNeutralClubmate = peers.Any(
            peer => Neutral(responder.Seat, peer.Seat) && Neutral(peer.Seat, responder.Seat));
        bool recipientHasMutuallyHostileClubmate = peers.Any(
            peer => Hostile(responder.Seat, peer.Seat) && Hostile(peer.Seat, responder.Seat));
        bool initiatorIsDatePartner = responder.DatePartners.Contains(asker.Seat);
        bool recipientHasOtherDatePartner = peersInDates.Length != 0;
        bool recipientStronglyLovesOrLikesOtherDatePartner = peersInDates.Any(
            seat => RelationshipLevel(responder.Seat, seat, 0) == 0 ||
                RelationshipLevel(responder.Seat, seat, 1) == 0);
        bool recipientHasFormalLover = _actors.Keys.Any(
            responder.HasLover);
        bool initiatorHasFormalLover = _actors.Keys.Any(
            asker.HasLover);
        bool inRecipientClubRoom = roomId == CampusSchedule.ClubRoomId(responder.Seat, details);

        return new(
            TopLove: initiatorHasHighestRecipientLove,
            NoClubmates: recipientHasNoClubmates,
            NeutralClubmate: recipientHasMutuallyNeutralClubmate,
            HostileClubmate: recipientHasMutuallyHostileClubmate,
            IsDatePartner: initiatorIsDatePartner,
            HasOtherDatePartner: recipientHasOtherDatePartner,
            LovesOrLikesOtherDatePartner: recipientStronglyLovesOrLikesOtherDatePartner,
            RecipientHasLover: recipientHasFormalLover,
            InitiatorHasLover: initiatorHasFormalLover,
            InRecipientClubRoom: inRecipientClubRoom,
            CycleDay: details.CycleDay,
            Weekday: details.Weekday);

        bool Neutral(int ownerSeat, int targetSeat)
        {
            return RelationshipLevel(ownerSeat, targetSeat, 0) == 2 && RelationshipLevel(ownerSeat, targetSeat, 1) == 2;
        }

        bool Hostile(int ownerSeat, int targetSeat)
        {
            return RelationshipLevel(ownerSeat, targetSeat, 2) == 0 || RelationshipLevel(ownerSeat, targetSeat, 3) == 0;
        }
    }

    internal static void RecordDate(Actor asker, Actor responder)
    {
        asker.Status.AddDate(responder.Seat, outgoing: true);
        responder.Status.AddDate(asker.Seat, outgoing: false);
    }

    // 455760 records the ordinary outcomes, and 45B360 updates club membership after recruitment.
    private static void ApplyRomanceOutcome(
        int actionId,
        int response,
        Actor asker,
        Actor responder)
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
            asker.RecordEvent(
                73,
                response,
                asker.Seat,
                responder.Seat);
            responder.RecordEvent(
                73,
                response,
                asker.Seat,
                responder.Seat);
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
            asker.RecordEvent(6, 0, responder.Seat);
            responder.RecordEvent(6, 0, asker.Seat);
            asker.SetRomanceLover(responder.Seat, false);
            responder.SetRomanceLover(asker.Seat, false);
            responder.Status.IncrementRomanceCounter(RomanceRejectedCounter);
        }

        static void Join(Actor actor, int partner)
        {
            // 51A240 looks for the partner in breakup history before incrementing this counter.
            if (!actor.Events(6).Any(
                breakupEvent =>
                {
                    byte partnerSeatByte = (byte)partner;

                    return breakupEvent.Seats.Contains(partnerSeatByte);
                }))
            {
                actor.Status.IncrementRomanceCounter(RomanceJoinedCounter);
            }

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
                _romance = CampusRomanceRules.Load(
                    _read);
            }
            catch (Exception error) when (error is IOException or InvalidDataException)
            {
                string loadWarningMessage = $"Could not load the original romance response table. {error.Message}";
                Godot.GD.PushWarning(loadWarningMessage);
            }
        }

        return _romance;
    }

    internal sealed partial class Actor
    {
        private readonly Dictionary<int, (bool Lover, int LoverDayWord)> _romanceLovers = new();

        internal IEnumerable<int> DatePartners
        {
            get
            {
                return Status.DatePartners;
            }
        }

        internal bool HasRecruitmentRecord(int asker)
        {
            return Status.HasRecruitmentRecord(asker);
        }

        internal void RecordMissedDateOpinion(int missedPartnerSeat)
        {
            // 5215B0 sets the grievance source for the remaining incoming date.
            SetOpinion(missedPartnerSeat, 0x4b, true);
            RefreshGrievance(missedPartnerSeat);
        }

        internal void SetRomanceLover(int loverSeat, bool lover)
        {
            int loverDayWord = 0;
            if (lover)
            {
                if (_romanceLovers.TryGetValue(loverSeat, out var existingLoverRecord))
                {
                    loverDayWord = existingLoverRecord.LoverDayWord;
                }
                else if (!_clearedContacts.Contains(loverSeat) && _lovers is not null)
                {
                    int loverDayWordOffset = loverSeat * ConflictLoverRecordSize + ConflictLoverDayOffset;
                    var loverDayWordBytes = _lovers.AsSpan(loverDayWordOffset, sizeof(int));
                    loverDayWord = BinaryPrimitives.ReadInt32LittleEndian(loverDayWordBytes);
                }
            }
            _romanceLovers[loverSeat] = (lover, loverDayWord);
        }


    }
}
