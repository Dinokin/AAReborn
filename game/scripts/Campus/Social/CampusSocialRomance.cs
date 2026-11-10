using System.Buffers.Binary;

internal sealed partial class CampusSocialState
{
    private CampusRomanceRules? _romance;
    private bool _loadedRomance;

    internal bool CanResolveRomance(int action, int initiator, int recipient, ClassData details, int room)
    {
        return initiator != recipient && _actors.ContainsKey(initiator) && _actors.ContainsKey(recipient) &&
            (action != 39 || room >= 0) && IsRomanceChoiceVisible(action, initiator, recipient, details.Weekday) &&
            GetRomanceRules() is not null && GetRules() is not null;
    }

    // 470E10 hides the second romance widget (date invitation) on Sunday.
    internal bool IsRomanceChoiceVisible(int action, int initiator, int recipient, DayOfWeek weekday) => action switch
    {
        39 or 41 => true,
        40 => weekday != DayOfWeek.Sunday,
        42 => !HasLover(initiator, recipient),
        43 => HasLover(initiator, recipient),
        _ => false,
    };

    internal CampusSocialOutcome? ResolveRomance(int action, int initiator, int recipient, ClassData details, int room,
        Func<int>? draw = null, Action<CampusSocialOutcome>? beforeEffects = null, int? playerResponse = null)
    {
        if (!CanResolveRomance(action, initiator, recipient, details, room) ||
            (playerResponse.HasValue && (recipient != _playerSeat || playerResponse is < 0 or > 2)))
            return null;

        draw ??= Draw;
        var asker = _actors[initiator];
        var responder = _actors[recipient];
        var towardAsker = _relationships[(recipient, initiator)];
        var towardResponder = _relationships[(initiator, recipient)];
        var key = (initiator, recipient, action);
        var prior = _recent.GetValueOrDefault(key);
        var context = RomanceContext(asker, responder, details, room);
        int score = _romance!.Score(action, asker, responder, towardAsker, prior, context);
        if (score != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            score = 1000;

        var rules = GetRules()!;
        int response = playerResponse ?? RollResponse();
        bool repeatedRefusal = response == 0 && prior.Total >= 3;
        int row = EffectRow();
        var outcome = new CampusSocialOutcome(action, initiator, recipient, response, score, row);
        beforeEffects?.Invoke(outcome);
        rules.ApplyRelationship(row, 4, responder, asker, towardAsker, draw);
        rules.ApplyRelationship(EffectRow(), 0, asker, responder, towardResponder, draw);
        int moodRow = EffectRow() + 5;
        rules.ApplyMood(moodRow, 0, asker, draw);
        rules.ApplyMood(moodRow, 9, responder, draw);

        ApplyRomanceOutcome(action, response, asker, responder);
        if (repeatedRefusal)
            responder.RecordEvent(69, 0, initiator);
        if (response == 2)
            responder.RecordEvent(71, 1, initiator);
        asker.Status.RecordAction(recipient, action, response, sent: true);
        responder.Status.RecordAction(initiator, action, response, sent: false);
        _recent[key] = prior.Add(response);
        _daily[key] = _daily.GetValueOrDefault(key).Add(response);
        asker.RefreshContactHistory(recipient);
        responder.RefreshContactHistory(initiator);
        responder.RefreshGrievance(initiator);
        return outcome;

        int RollResponse()
        {
            int roll = draw() % 101;
            if (score <= 0 || roll > score)
                return 0;
            return score < 100 && responder.HasTrait(34) && rules.Ignores(action, draw()) ? 2 : 1;
        }

        int EffectRow() => response == 2 ? 184 : repeatedRefusal ? 185 :
            CampusRomanceRules.EffectRow(action, response, asker, responder, towardAsker, context.InitiatorHasLover);
    }

    internal bool WriteRomanceLover(BinaryWriter writer, int owner, int other) =>
        _actors.TryGetValue(owner, out var actor) && actor.WriteRomanceLover(writer, other);

    internal int? RomanceCounter(int owner, int index) =>
        _actors.TryGetValue(owner, out var actor) ? actor.Status.RomanceCounter(index) : null;

    internal bool HasDatePromise(int owner, int other) =>
        _actors.TryGetValue(owner, out var actor) && actor.DatePartners.Contains(other);

    internal bool HasOtherDatePromise(int owner, int other) => !HasDatePromise(owner, other) &&
        _actors.TryGetValue(owner, out var actor) && actor.DatePartners.Any();

    internal bool HasOutgoingDatePromise(int owner, int other) =>
        _actors.TryGetValue(owner, out var actor) && actor.Status.OutgoingDates.Contains(other);

    internal bool IsFormerLover(int owner, int other) =>
        _actors.TryGetValue(owner, out var actor) && !actor.HasLover(other) &&
        actor.Events(6).Any(entry => entry.Seats.Contains((byte)other));

    internal bool IsDominantRelationship(int owner, int other, int axis) =>
        _relationships.TryGetValue((owner, other), out var relation) && relation.Dominates(axis);

    // 55EF10 runs this settlement as Sunday changes to period 8.
    internal void SettleSundayDates(Func<int>? draw = null)
    {
        if (!_actors.Values.Any(actor => actor.Status.OutgoingDates.Count != 0 || actor.Status.IncomingDates.Count != 0))
            return;
        draw ??= Draw;
        var rules = GetRules();
        var table = ReadActivityTable("jg2_01_02_07.lst", 32, 4);
        int[]? missedDatePoints = table?[2].Select(value => (int)value).ToArray();
        foreach (var asker in _actors.Values)
        {
            if (!asker.IsPlayer)
            {
                foreach (int other in asker.Status.OutgoingDates.ToArray())
                    if (other != _playerSeat && draw() % 2 == 0)
                        CompletePromisedDate(asker.Seat, other, null, draw);
            }
            foreach (int other in asker.Status.OutgoingDates)
            {
                if (other == asker.Seat || !_actors.TryGetValue(other, out var responder))
                    continue;
                asker.RecordEvent(22, 0, asker.Seat, other);
                if (rules is not null)
                {
                    rules.ApplySpecialMood(9, asker, draw);
                    if (missedDatePoints is not null)
                        rules.ApplyRelationshipValues(missedDatePoints, asker, responder, _relationships[(asker.Seat, other)],
                            draw, requireTransformedSum: false);
                    rules.ApplySpecialMood(24, responder, draw);
                }
            }
            foreach (int other in asker.Status.IncomingDates)
                if (other != asker.Seat && _actors.ContainsKey(other))
                    asker.RecordMissedDateOpinion(other);
            asker.Status.ClearDates();
        }
    }

    internal int? CompletePromisedDate(int initiator, int recipient, int? playerChoice, Func<int>? draw = null)
    {
        if (initiator == recipient || !_actors.TryGetValue(initiator, out var asker) ||
            !_actors.TryGetValue(recipient, out var responder) || !HasDatePromise(initiator, recipient))
            return null;
        draw ??= Draw;
        int? outcome = ApplyActivityOutcome(103, 3, asker, [responder], draw, playerChoice);
        if (outcome is not { } result)
            return null;

        // 568910 commits date history, deletes the promises, and dispatches 545140 and 53DF80.
        int[] seats = [initiator, recipient];
        foreach (var actor in new[] { asker, responder })
        {
            actor.RecordEvent(20, result, seats);
            if (result == 3)
                actor.RecordEvent(21, 0, seats);
        }
        asker.Status.RemoveDate(recipient);
        responder.Status.RemoveDate(initiator);
        if (GetRules() is { } rules)
        {
            if (LoadActivityRelationships() is { } rows)
            {
                var points = rows[35 + result];
                rules.ApplyRelationshipValues(points, responder, asker, _relationships[(recipient, initiator)], draw);
                rules.ApplyRelationshipValues(points, asker, responder, _relationships[(initiator, recipient)], draw);
            }
            rules.ApplyTrainingMood(36 + result, responder, draw);
            rules.ApplyTrainingMood(36 + result, asker, draw);
        }
        return result;
    }

    private CampusRomanceRules.Context RomanceContext(Actor asker, Actor responder, ClassData details, int room)
    {
        var peers = _actors.Values.Where(actor => actor.Seat != responder.Seat && actor.Club == responder.Club).ToArray();
        var peersInDates = responder.DatePartners.Where(seat => seat != asker.Seat).ToArray();
        var relations = _relationships.Where(pair => pair.Key.Owner == responder.Seat && pair.Value.Levels[0] == 0);
        var directed = _relationships[(responder.Seat, asker.Seat)];
        bool topLove = directed.Levels[0] == 0 && relations.All(pair => pair.Value.Counts[0] <= directed.Counts[0]);
        return new(
            TopLove: topLove,
            NoClubmates: peers.Length == 0,
            NeutralClubmate: peers.Any(peer => Neutral(responder.Seat, peer.Seat) && Neutral(peer.Seat, responder.Seat)),
            HostileClubmate: peers.Any(peer => Hostile(responder.Seat, peer.Seat) && Hostile(peer.Seat, responder.Seat)),
            IsDatePartner: responder.DatePartners.Contains(asker.Seat),
            HasOtherDatePartner: peersInDates.Length != 0,
            LovesOrLikesOtherDatePartner: peersInDates.Any(seat => RelationshipLevel(responder.Seat, seat, 0) == 0 ||
                RelationshipLevel(responder.Seat, seat, 1) == 0),
            RecipientHasLover: _actors.Keys.Any(responder.HasLover),
            InitiatorHasLover: _actors.Keys.Any(asker.HasLover),
            InRecipientClubRoom: room == SchoolSchedule.ClubRoom(responder.Seat, details),
            CycleDay: details.CycleDay,
            Weekday: details.Weekday);

        bool Neutral(int owner, int other) => RelationshipLevel(owner, other, 0) == 2 && RelationshipLevel(owner, other, 1) == 2;
        bool Hostile(int owner, int other) => RelationshipLevel(owner, other, 2) == 0 || RelationshipLevel(owner, other, 3) == 0;
    }

    // 455760 records the ordinary outcomes, and 45B360 updates club membership after recruitment.
    private static void ApplyRomanceOutcome(int action, int response, Actor asker, Actor responder)
    {
        switch (action)
        {
            case 39 when response == 1:
                responder.Club = asker.Club;
                break;
            case 40 when response == 1:
                asker.Status.AddDate(responder.Seat, outgoing: true);
                responder.Status.AddDate(asker.Seat, outgoing: false);
                break;
            case 42:
                asker.RecordEvent(73, response, asker.Seat, responder.Seat);
                responder.RecordEvent(73, response, asker.Seat, responder.Seat);
                if (response == 1)
                {
                    Join(asker, responder.Seat);
                    Join(responder, asker.Seat);
                }
                else if (response == 0)
                    asker.Status.IncrementRomanceCounter(1);
                break;
            case 43 when response == 1:
                asker.RecordEvent(6, 0, responder.Seat);
                responder.RecordEvent(6, 0, asker.Seat);
                asker.SetRomanceLover(responder.Seat, false);
                responder.SetRomanceLover(asker.Seat, false);
                responder.Status.IncrementRomanceCounter(1);
                break;
        }

        static void Join(Actor actor, int partner)
        {
            // 51A240 looks for the partner in breakup history before incrementing this counter.
            if (!actor.Events(6).Any(entry => entry.Seats.Contains((byte)partner)))
                actor.Status.IncrementRomanceCounter(0);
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
                Godot.GD.PushWarning($"Could not load the original romance response table. {error.Message}");
            }
        }
        return _romance;
    }

    internal sealed partial class Actor
    {
        private readonly Dictionary<int, (bool Lover, int Secondary)> _romanceLovers = new();

        internal IEnumerable<int> DatePartners => Status.DatePartners.Where(seat => !_clearedContacts.Contains(seat));

        internal bool HasRecruitmentRecord(int asker) => !_clearedContacts.Contains(asker) && Status.HasRecruitmentRecord(asker);

        internal void RecordMissedDateOpinion(int other)
        {
            // 5215B0 sets the grievance source for the remaining incoming date.
            SetOpinion(other, 0x4b, true);
            RefreshGrievance(other);
        }

        internal void SetRomanceLover(int other, bool lover)
        {
            int secondary = lover ? _romanceLovers.TryGetValue(other, out var current) ? current.Secondary :
                _clearedContacts.Contains(other) || _lovers is null ? 0 :
                BinaryPrimitives.ReadInt32LittleEndian(_lovers.AsSpan(other * 5 + 1, 4)) : 0;
            _romanceLovers[other] = (lover, secondary);
        }

        internal bool WriteRomanceLover(BinaryWriter writer, int other)
        {
            if (!_romanceLovers.TryGetValue(other, out var entry))
                return false;
            writer.Write((byte)(entry.Lover ? 1 : 0));
            writer.Write(entry.Secondary);
            return true;
        }
    }
}
