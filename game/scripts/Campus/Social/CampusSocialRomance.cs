using System.Buffers.Binary;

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
        int action,
        int initiator,
        int recipient,
        ClassData details,
        int room)
    {
        return initiator != recipient && _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient) &&
            (action != (int)CampusAction.RecruitToClub || room >= 0) && IsRomanceChoiceVisible(
                action,
                initiator,
                recipient,
                details.Weekday) &&
            GetRomanceRules() is not null && GetRules() is not null;
    }

    // 470E10 hides the second romance widget (date invitation) on Sunday.
    internal bool IsRomanceChoiceVisible(
        int action,
        int initiator,
        int recipient,
        DayOfWeek weekday)
    {
        return action switch
        {
            (int)CampusAction.RecruitToClub or (int)CampusAction.Confess => true,
            (int)CampusAction.InviteOnDate => weekday != DayOfWeek.Sunday,
            (int)CampusAction.AskToBeLovers => !HasLover(initiator, recipient),
            (int)CampusAction.BreakUp => HasLover(initiator, recipient),
            _ => false,
        };
    }

    internal CampusSocialOutcome? ResolveRomance(
        int action,
        int initiator,
        int recipient,
        ClassData details,
        int room,
        Func<int>? draw = null,
        Action<CampusSocialOutcome>? beforeEffects = null,
        int? playerResponse = null)
    {
        return ResolveRomanceCore(
            action,
            initiator,
            recipient,
            details,
            room,
            draw,
            beforeEffects,
            playerResponse,
            nativeNpc: false);
    }

    private CampusSocialOutcome? ResolveRomanceCore(
        int action,
        int initiator,
        int recipient,
        ClassData details,
        int room,
        Func<int>? draw,
        Action<CampusSocialOutcome>? beforeEffects,
        int? playerResponse,
        bool nativeNpc)
    {
        bool canResolve;
        if (nativeNpc)
        {
            canResolve = CanResolveNpcRomance(
                action,
                initiator,
                recipient,
                details,
                room);
        }
        else
        {
            canResolve = CanResolveRomance(
                action,
                initiator,
                recipient,
                details,
                room);
        }

        bool invalidManualResponse = playerResponse.HasValue && (recipient != _playerSeat || playerResponse is < (int)CampusResponse.Refused or > (int)CampusResponse.Pardon);
        if (!canResolve || invalidManualResponse)
        {
            return null;
        }

        draw ??= Draw;
        var asker = _actors[initiator];
        var responder = _actors[recipient];
        var towardAsker = _relationships[(recipient, initiator)];
        var towardResponder = _relationships[(initiator, recipient)];
        var key = (initiator, recipient, action);
        var prior = _recent.GetValueOrDefault(key);
        var context = RomanceContext(
            asker,
            responder,
            details,
            room);
        int score = _romance!.Score(
            action,
            asker,
            responder,
            towardAsker,
            prior,
            context);
        if (score != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
        {
            score = ForcedPlayerResponseChance;
        }

        var rules = GetRules()!;
        int response = playerResponse ?? RollResponse();
        if (playerResponse.HasValue)
        {
            RecordOutcome();
        }

        int row = EffectRow();
        var outcome = new CampusSocialOutcome(
            action,
            initiator,
            recipient,
            response,
            score,
            row);
        if (playerResponse.HasValue)
        {
            beforeEffects?.Invoke(outcome);
            RefreshRomanceOpinionOutcome(outcome);
        }

        if (playerResponse.HasValue)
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

        if (!playerResponse.HasValue)
        {
            beforeEffects?.Invoke(outcome);
        }

        if (!playerResponse.HasValue)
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
                if (rules.Ignores(action, ignoreDraw))
                {
                    return (int)CampusResponse.Pardon;
                }
            }

            return (int)CampusResponse.Accepted;
        }

        bool RepeatedRefusal()
        {
            uint attempts = _recent.GetValueOrDefault(key).Total;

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
                action,
                response,
                asker,
                responder,
                towardAsker,
                context.InitiatorHasLover);
        }

        void Relationship(
            Actor owner,
            Actor other,
            CampusSocialRelation relation,
            int block)
        {
            int relationshipRow = EffectRow();
            rules.ApplyRelationship(
                relationshipRow,
                block,
                owner,
                other,
                relation,
                draw);
        }

        void Mood(Actor owner, int block)
        {
            if (RepeatedRefusal())
            {
                responder.RecordEvent(69, 0, initiator);
            }

            int moodRow = EffectRow() + RomanceMoodRowOffset;
            var other = responder;
            if (owner == responder)
            {
                other = asker;
            }

            rules.ApplyMood(
                moodRow,
                block,
                owner,
                draw,
                other);
        }

        void RecordOutcome()
        {
            //458D70 records and tallies a manual reply before selectors read
            //the transient action counters;587C00 does so after its effects.
            ApplyRomanceOutcome(
                action,
                response,
                asker,
                responder);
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
            _recent[key] = _recent.GetValueOrDefault(key).Add(response);
            _daily[key] = _daily.GetValueOrDefault(key).Add(response);
        }
    }

    internal bool WriteRomanceLover(BinaryWriter writer, int owner, int other)
    {
        return _actors.TryGetValue(owner, out var actor) && actor.WriteRomanceLover(writer, other);
    }

    internal int? RomanceCounter(int owner, int index)
    {
        return _actors.TryGetValue(owner, out var actor) ? actor.Status.RomanceCounter(index) : null;
    }

    internal bool HasDatePromise(int owner, int other)
    {
        return _actors.TryGetValue(owner, out var actor) && actor.DatePartners.Contains(other);
    }

    internal bool HasOtherDatePromise(int owner, int other)
    {
        return !HasDatePromise(owner, other) &&
        _actors.TryGetValue(owner, out var actor) && actor.DatePartners.Any();
    }

    internal bool HasOutgoingDatePromise(int owner, int other)
    {
        return _actors.TryGetValue(owner, out var actor) && actor.Status.OutgoingDates.Contains(other);
    }

    internal bool IsFormerLover(int owner, int other)
    {
        return _actors.TryGetValue(owner, out var actor) && !actor.HasLover(other) &&
        actor.Events(6).Any(
            entry =>
            {
                byte otherSeat = (byte)other;

                return entry.Seats.Contains(otherSeat);
            });
    }

    internal bool IsDominantRelationship(int owner, int other, int axis)
    {
        var key = (owner, other);

        return _relationships.TryGetValue(key, out var relation) && relation.Dominates(axis);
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
        const int promisedDateLotteryOutcomes = 2;
        const int promisedDateAcceptedOutcome = 0;

        if (asker.Status.OutgoingDates.Count == 0 && asker.Status.IncomingDates.Count == 0)
        {
            return;
        }

        var rules = GetRules();

        if (!asker.IsPlayer)
        {
            foreach (int other in asker.Status.OutgoingDates.ToArray())
            {
                if (other != _playerSeat && draw() % promisedDateLotteryOutcomes == promisedDateAcceptedOutcome && present.Contains(other))
                {
                    CompletePromisedDate(
                        asker.Seat,
                        other,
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

        foreach (int other in asker.Status.OutgoingDates)
        {
            if (other == asker.Seat || !present.Contains(other) || !_actors.TryGetValue(other, out var responder))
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
                var relation = _relationships[(asker.Seat, other)];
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

        foreach (int other in asker.Status.IncomingDates)
        {
            if (other != asker.Seat && present.Contains(other) && _actors.ContainsKey(other))
            {
                asker.RecordMissedDateOpinion(other);
            }
        }
    }

    private static void FinishSundayDateHistory(Actor owner)
    {
        const int missedDateEvent = 22;
        const int missedDateValue = 0;

        //519D30 records all remaining outgoing dates after effects, then clears
        //both date vectors. Its caller ages the new history after this phase.
        foreach (int other in owner.Status.OutgoingDates)
        {
            owner.RecordEvent(
                missedDateEvent,
                missedDateValue,
                owner.Seat,
                other);
        }

        owner.Status.ClearDates();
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
        int? outcome = ApplyActivityOutcome(
            PromisedDateAction,
            GroupTrainingModeCount,
            asker,
            attendees,
            draw,
            playerChoice);
        if (outcome is not { } result)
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
            actor.RecordEvent(20, result, seats);
            if (result == GroupBestOutcome)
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
                var points = rows[PromisedDateRelationshipRow + result];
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
            global::CampusSocialRules receiverRules = rules;
            int computedRow = PromisedDateMoodRow + result;
            receiverRules.ApplyTrainingMood(
                computedRow,
                responder,
                draw);
            global::CampusSocialRules receiverRules2 = rules;
            int computedRow2 = PromisedDateMoodRow + result;
            receiverRules2.ApplyTrainingMood(
                computedRow2,
                asker,
                draw);
        }

        return result;
    }

    private CampusRomanceRules.Context RomanceContext(
        Actor asker,
        Actor responder,
        ClassData details,
        int room)
    {
        var peers = _actors.Values.Where(
            actor => actor.Seat != responder.Seat && actor.Club == responder.Club).ToArray();
        var peersInDates = responder.DatePartners.Where(
            seat => seat != asker.Seat).ToArray();
        bool topLove = IsHighestLove(responder.Seat, asker.Seat);

        bool computedTopLove = topLove;
        bool computedNoClubmates = peers.Length == 0;
        bool computedNeutralClubmate = peers.Any(
            peer => Neutral(responder.Seat, peer.Seat) && Neutral(peer.Seat, responder.Seat));
        bool computedHostileClubmate = peers.Any(
            peer => Hostile(responder.Seat, peer.Seat) && Hostile(peer.Seat, responder.Seat));
        bool computedIsDatePartner = responder.DatePartners.Contains(asker.Seat);
        bool computedHasOtherDatePartner = peersInDates.Length != 0;
        bool computedLovesOrLikesOtherDatePartner = peersInDates.Any(
            seat => RelationshipLevel(responder.Seat, seat, 0) == 0 ||
                RelationshipLevel(responder.Seat, seat, 1) == 0);
        bool computedRecipientHasLover = _actors.Keys.Any(
            responder.HasLover);
        bool computedInitiatorHasLover = _actors.Keys.Any(
            asker.HasLover);
        bool computedInRecipientClubRoom = room == CampusSchedule.ClubRoom(responder.Seat, details);

        return new(
            TopLove: computedTopLove,
            NoClubmates: computedNoClubmates,
            NeutralClubmate: computedNeutralClubmate,
            HostileClubmate: computedHostileClubmate,
            IsDatePartner: computedIsDatePartner,
            HasOtherDatePartner: computedHasOtherDatePartner,
            LovesOrLikesOtherDatePartner: computedLovesOrLikesOtherDatePartner,
            RecipientHasLover: computedRecipientHasLover,
            InitiatorHasLover: computedInitiatorHasLover,
            InRecipientClubRoom: computedInRecipientClubRoom,
            CycleDay: details.CycleDay,
            Weekday: details.Weekday);

        bool Neutral(int owner, int other)
        {
            return RelationshipLevel(owner, other, 0) == 2 && RelationshipLevel(owner, other, 1) == 2;
        }

        bool Hostile(int owner, int other)
        {
            return RelationshipLevel(owner, other, 2) == 0 || RelationshipLevel(owner, other, 3) == 0;
        }
    }

    // 455760 records the ordinary outcomes, and 45B360 updates club membership after recruitment.
    private static void ApplyRomanceOutcome(
        int action,
        int response,
        Actor asker,
        Actor responder)
    {
        switch (action)
        {
            case (int)CampusAction.RecruitToClub when response == (int)CampusResponse.Accepted:
                responder.Club = asker.Club;
                break;
            case (int)CampusAction.InviteOnDate when response == (int)CampusResponse.Accepted:
                asker.Status.AddDate(responder.Seat, outgoing: true);
                responder.Status.AddDate(asker.Seat, outgoing: false);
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
                entry =>
                {
                    byte partnerSeat = (byte)partner;

                    return entry.Seats.Contains(partnerSeat);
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
                string computedMessage = $"Could not load the original romance response table. {error.Message}";
                Godot.GD.PushWarning(computedMessage);
            }
        }

        return _romance;
    }

    internal sealed partial class Actor
    {
        private readonly Dictionary<int, (bool Lover, int Secondary)> _romanceLovers = new();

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

        internal void RecordMissedDateOpinion(int other)
        {
            // 5215B0 sets the grievance source for the remaining incoming date.
            SetOpinion(other, 0x4b, true);
            RefreshGrievance(other);
        }

        internal void SetRomanceLover(int other, bool lover)
        {
            int secondary = 0;
            if (lover)
            {
                if (_romanceLovers.TryGetValue(other, out var current))
                {
                    secondary = current.Secondary;
                }
                else if (!_clearedContacts.Contains(other) && _lovers is not null)
                {
                    int offset = other * ConflictLoverRecordSize + ConflictLoverDayOffset;
                    var field = _lovers.AsSpan(offset, sizeof(int));
                    secondary = BinaryPrimitives.ReadInt32LittleEndian(field);
                }
            }
            _romanceLovers[other] = (lover, secondary);
        }

        internal bool WriteRomanceLover(BinaryWriter writer, int other)
        {
            if (!_romanceLovers.TryGetValue(other, out var entry))
            {
                return false;
            }

            global::System.IO.BinaryWriter receiverWriter = writer;
            byte computedValue = (byte)(entry.Lover ? 1 : 0);
            receiverWriter.Write(computedValue);
            writer.Write(entry.Secondary);

            return true;
        }
    }
}
