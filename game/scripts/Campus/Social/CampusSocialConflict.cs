using System.Buffers.Binary;

internal enum CampusEncounterRoute
{
    Invitation,
    Forced,
    ForcedByLovedOne,
    SavedAgreement,
}

internal sealed record CampusEncounterRequest(int Action, int InitiatorSeat, int RecipientSeat, int Room,
    CampusEncounterRoute Route, int? GroupAction = null);

internal sealed partial class CampusSocialState
{
    private CampusConflictRules? _conflictRules;
    private bool _loadedConflictRules;
    private readonly HashSet<CampusSocialOutcome> _pendingFights = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<CampusSocialOutcome> _pendingEncounters = new(ReferenceEqualityComparer.Instance);

    internal static bool IsEncounterConversation(int action) => action is 36 or 38 or 47 or 48;

    internal bool CanResolveConflict(int action, int initiator, int recipient, int? subject = null)
    {
        if (action is not (>= 33 and <= 38 or >= 44 and <= 51) || initiator == recipient ||
            !_actors.ContainsKey(initiator) || !_actors.ContainsKey(recipient))
            return false;
        if (action == 33 && CampusSocialRules.AdditionalFlag("disable_insults_and_rumors"))
            return false;
        if (action == 34 && CampusSocialRules.AdditionalFlag("disable_violence"))
            return false;
        if (action == 35 ? subject is not { } seat || !CanDiscuss(action, initiator, recipient, seat) : subject is not null)
            return false;
        if (!_loadedConflictRules)
        {
            _loadedConflictRules = true;
            _conflictRules = CampusConflictRules.Load(_read);
        }
        return _conflictRules is not null && GetRules() is not null &&
            (action != 34 || LoadActivityRelationships() is not null);
    }

    internal CampusSocialOutcome? ResolveConflict(int action, int initiator, int recipient, int? subject = null,
        Func<int>? draw = null, int? initiatorDestination = null, bool recipientHasPendingMeeting = false,
        bool destinationUnoccupied = false, int? meetingRoom = null, int routeContext = 0, bool witnessedFight = false,
        Action<CampusSocialOutcome>? beforeEffects = null, int? conversationRoom = null, int cycleDay = 1,
        int roomOccupants = 2, int? playerResponse = null, bool hasEncounterWitness = false)
    {
        if (!CanResolveConflict(action, initiator, recipient, subject) || action == 51 && meetingRoom is null)
            return null;

        draw ??= Draw;
        var asker = _actors[initiator];
        var responder = _actors[recipient];
        var towardAsker = _relationships[(recipient, initiator)];
        var towardResponder = _relationships[(initiator, recipient)];
        var key = (initiator, recipient, action);
        var prior = _recent.GetValueOrDefault(key);
        bool forcedBefore = responder.Status.Action(initiator, 38, sent: false).Acceptances > 0;
        bool affection = action is >= 44 and <= 48;
        bool highestLove = affection && IsHighestLove(recipient, initiator);
        bool initiatorHasLover = asker.HasLover(recipient) || HasOtherLover(initiator, recipient);
        int score = _conflictRules!.Score(action, asker, responder, towardAsker, prior, initiatorDestination,
            recipientHasPendingMeeting || responder.Status.HasMeetings, destinationUnoccupied, forcedBefore,
            highestLove, HasOtherLover(recipient, initiator), initiatorHasLover,
            HasDailyAcceptedReceived(recipient, 9), HasDailyAcceptedReceived(recipient, 8), witnessedFight,
            conversationRoom, cycleDay, roomOccupants, hasEncounterWitness);
        if (score != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            score = 1000;

        var rules = _rules!;
        int response = playerResponse ?? 0;
        if (playerResponse is null)
        {
            int roll = draw() % 101;
            if (score > 0 && roll <= score)
                response = score < 100 && responder.HasTrait(34) && rules.Ignores(action, draw()) ? 2 : 1;
        }

        bool repeatedRefusal = response == 0 && (affection || action is 50 or 51) && prior.Total >= 3;
        bool acceptedPreviously = HadAcceptedAction(initiator, recipient, action);
        var (row, moodRow) = CampusConflictRules.Effects(action, response, repeatedRefusal, asker, responder, towardAsker,
            acceptedPreviously, cycleDay, roomOccupants, initiatorHasLover, prior.Refusals != 0);
        var outcome = new CampusSocialOutcome(action, initiator, recipient, response, score, row, subject);
        beforeEffects?.Invoke(outcome);
        if (row >= 0)
        {
            rules.ApplyRelationship(row, 4, responder, asker, towardAsker, draw);
            rules.ApplyRelationship(row, 0, asker, responder, towardResponder, draw);
        }
        if (moodRow >= 0)
        {
            rules.ApplyMood(moodRow, 0, asker, draw);
            rules.ApplyMood(moodRow, 9, responder, draw);
        }

        // 0x455760 stores the Ignore request and the common conflict result before advancing action tallies.
        if (action == 35 && subject is { } ignoredSeat)
        {
            asker.RecordEvent(65, response, initiator, recipient, ignoredSeat);
            responder.RecordEvent(65, response, initiator, recipient, ignoredSeat);
        }
        if (action is >= 35 and <= 38)
        {
            int accepted = response == 1 ? 1 : 0;
            asker.RecordEvent(66, accepted, initiator, recipient);
            responder.RecordEvent(66, accepted, initiator, recipient);
        }
        if (response == 1 && action == 51 && meetingRoom is { } room)
        {
            asker.Status.RecordMeeting(recipient, room, sent: true, routeContext);
            responder.Status.RecordMeeting(initiator, room, sent: false);
        }
        if (response == 1 && action == 46)
        {
            asker.RecordEvent(4, 0, recipient);
            responder.RecordEvent(4, 0, initiator);
        }
        if (response == 1 && action == 47)
            asker.RecordEvent(5, 0, recipient);
        if (response == 0 && action == 48)
        {
            asker.RecordEvent(72, 0, recipient, initiator);
            responder.RecordEvent(72, 0, recipient, initiator);
        }
        if (response == 2)
            responder.RecordEvent(71, 1, initiator);
        if (repeatedRefusal)
            responder.RecordEvent(69, 0, initiator);
        asker.Status.RecordAction(recipient, action, response, sent: true);
        responder.Status.RecordAction(initiator, action, response, sent: false);
        _recent[key] = _recent.GetValueOrDefault(key).Add(response);
        _daily[key] = _daily.GetValueOrDefault(key).Add(response);
        if (action == 33 && !responder.HasTrait(31))
            responder.SetOpinion(initiator, 0x47, true); // 0x520EF0
        asker.RefreshContactHistory(recipient);
        responder.RefreshContactHistory(initiator);
        responder.RefreshGrievance(initiator);
        if (action == 34 && response == 1)
            _pendingFights.Add(outcome);
        if (action is 38 or 48 && response == 1)
            _pendingEncounters.Add(outcome);
        return outcome;
    }

    internal CampusEncounterRequest? GetEncounterRequest(CampusSocialOutcome outcome, int room)
    {
        if (!_pendingEncounters.Remove(outcome) ||
            !_actors.TryGetValue(outcome.InitiatorSeat, out var initiator) ||
            !_actors.TryGetValue(outcome.RecipientSeat, out var recipient))
            return null;

        // 0x45BC80 finalizes the accepted conversation and consumes a matching prior agreement.
        var route = CampusEncounterRoute.Invitation;
        if (outcome.Action == 38)
            route = RelationshipLevel(recipient.Seat, initiator.Seat, 0) == 0
                ? CampusEncounterRoute.ForcedByLovedOne : CampusEncounterRoute.Forced;
        else if (initiator.Status.EncounterAgreement(0, recipient.Seat) is > 0)
        {
            initiator.Status.ConsumeEncounterAgreements(recipient.Seat);
            recipient.Status.ConsumeEncounterAgreements(initiator.Seat);
            RefreshAgreementOpinion(initiator, recipient.Seat);
            RefreshAgreementOpinion(recipient, initiator.Seat);
            route = CampusEncounterRoute.SavedAgreement;
        }
        return new(outcome.Action, initiator.Seat, recipient.Seat, room, route);

        // 521200 refreshes both directions after 519560 and 519700 remove the records.
        static void RefreshAgreementOpinion(Actor actor, int other) => actor.SetOpinion(other, 0x3f,
            actor.Status.EncounterAgreement(0, other) is not null || actor.Status.EncounterAgreement(1, other) is not null);
    }

    internal bool IsHighestLove(int owner, int other) =>
        _relationships.TryGetValue((owner, other), out var relation) && relation.Levels[0] == 0 &&
        !_relationships.Any(entry => entry.Key.Owner == owner && entry.Value.Levels[0] == 0 &&
            entry.Value.Counts[0] > relation.Counts[0]);

    internal bool HasNpcRoomReservation(int owner, int room) =>
        _actors.TryGetValue(owner, out var actor) && actor.Status.HasNpcRoomReservation(room);

    internal int CycleRisk(int owner, int day) => _actors.TryGetValue(owner, out var actor) ? actor.CycleRisk(day) : 0;

    internal (int DaysLovers, int PairCount, int ContactCount, int Compatibility, byte? AgreementFrom, byte? AgreementTo)
        EncounterTargetState(int owner, int other) => _actors.TryGetValue(owner, out var actor)
            ? (actor.DaysLovers(other), actor.Status.PairEncounterCount(other), actor.Status.PairContactCount(other),
                actor.CompatibilityWith(other), actor.Status.EncounterAgreement(0, other), actor.Status.EncounterAgreement(1, other))
            : default;

    internal CampusActionRecord DailyConversation(int initiator, int recipient, int action) =>
        _daily.GetValueOrDefault((initiator, recipient, action));

    internal sealed partial class Actor
    {
        internal bool HasEncounterExperience => (_encounterExperience & 1) != 0 || EncounterCardFields[0x69f] != 0;
        internal bool PrefersEncounterType => Card[RosterCard.PreviewLength(Card) + 0x6d1] != 0;

        internal int CompatibilityWith(int seat) => (uint)seat >= ClassSaves.SeatCount ? 0 :
            _encounterCompatibility.TryGetValue(seat, out int changed) ? changed :
            BinaryPrimitives.ReadInt32LittleEndian(EncounterCardFields[(0x6e7 + seat * 4)..]);

        internal int CycleRisk(int cycleDay)
        {
            if (CampusSocialRules.AdditionalFlag("pregnancy_chance_enabled"))
                return GameSettings.Instance!.GetValue("additional", "pregnancy_chance").AsInt32();
            return HasTrait(36) ? 0 : Card[RosterCard.PreviewLength(Card) + 0x6d9 + (Math.Max(1, cycleDay) - 1) % 14];
        }

        internal int DaysLovers(int seat) => (uint)seat >= ClassSaves.SeatCount || _clearedContacts.Contains(seat) ? 0 :
            _romanceLovers.TryGetValue(seat, out var entry) ? (byte)entry.Secondary : _lovers?[seat * 5 + 1] ?? 0;

        internal void AdvanceLoverDays()
        {
            for (int seat = 0; seat < ClassSaves.SeatCount; seat++)
            {
                if (!HasLover(seat))
                    continue;
                int raw = _romanceLovers.TryGetValue(seat, out var entry) ? entry.Secondary :
                    BinaryPrimitives.ReadInt32LittleEndian(_lovers!.AsSpan(seat * 5 + 1));
                int days = Math.Min(16, (raw & 0xff) + 1);
                _romanceLovers[seat] = (true, (raw & ~0xff) | days);
            }
        }
    }

    internal bool HadAcceptedAction(int initiator, int recipient, int action) =>
        _actors.TryGetValue(recipient, out var actor) && actor.Status.Action(initiator, action, sent: false).Acceptances > 0;

    internal int? CompleteFight(CampusSocialOutcome outcome, Func<int>? draw = null)
    {
        if (!_pendingFights.Remove(outcome) ||
            !_actors.TryGetValue(outcome.InitiatorSeat, out var initiator) ||
            !_actors.TryGetValue(outcome.RecipientSeat, out var recipient) ||
            GetRules() is not { } rules || LoadActivityRelationships() is not { } rows)
            return null;

        draw ??= Draw;
        bool initiatorWon = CampusConflictRules.InitiatorWinsFight(initiator, recipient, draw);
        var winner = initiatorWon ? initiator : recipient;
        var loser = initiatorWon ? recipient : initiator;
        // 0x45CB40 invokes 0x543120 and 0x53DE00 for the participants in initiator order.
        ApplyResult(initiator, recipient, initiatorWon);
        ApplyResult(recipient, initiator, !initiatorWon);
        rules.ApplyTrainingMood(initiatorWon ? 32 : 33, initiator, draw);
        rules.ApplyTrainingMood(initiatorWon ? 33 : 32, recipient, draw);
        loser.SetOpinion(winner.Seat, 0x48, true);
        loser.RefreshGrievance(winner.Seat);
        initiator.RecordEvent(30, initiatorWon ? 0 : 1, initiator.Seat, recipient.Seat);
        recipient.RecordEvent(30, initiatorWon ? 1 : 0, initiator.Seat, recipient.Seat);
        winner.Status.IncrementFixedCounter(0);
        return winner.Seat;

        void ApplyResult(Actor owner, Actor other, bool won) =>
            rules.ApplyRelationshipValues(rows[won ? 32 : 33], owner, other, _relationships[(owner.Seat, other.Seat)], draw);
    }

    internal int FightStyle(int seat) => _actors.TryGetValue(seat, out var actor) ? CampusConflictRules.FightStyle(actor) : 0;

    internal int LiveVictoryCount(int seat) => _actors.TryGetValue(seat, out var actor) ? actor.Status.FixedCounter(0) : 0;

    internal int LiveClassesSkipped(int seat) => _actors.TryGetValue(seat, out var actor) ? actor.Status.FixedCounter(1) : 0;

    internal void RecordClassSkipped(int seat)
    {
        if (_actors.TryGetValue(seat, out var actor))
            actor.Status.IncrementFixedCounter(1); // 0x51AF00 increments the native status at +0x1E0.
    }

    internal IEnumerable<(int Requester, int Room)> PendingMeetings(int recipient) =>
        _actors.TryGetValue(recipient, out var actor)
            ? actor.Status.IncomingMeetings.Where(meeting => _actors.ContainsKey(meeting.Requester))
            : [];

    internal void CompleteMeeting(int recipient, int requester, int room)
    {
        if (_actors.TryGetValue(recipient, out var responder))
            responder.Status.CompleteMeeting(requester, room, sent: false);
        if (_actors.TryGetValue(requester, out var asker))
            asker.Status.CompleteMeeting(recipient, room, sent: true);
    }

    internal void ClearPendingMeetings()
    {
        foreach (var actor in _actors.Values)
            actor.Status.ClearMeetings();
    }

    internal void RecordFollowTimeout(int follower, int leader)
    {
        if (_actors.TryGetValue(leader, out var actor))
            actor.RecordEvent(67, 0, follower); // 0x570170 records the departing follower on the leader.
    }
}
