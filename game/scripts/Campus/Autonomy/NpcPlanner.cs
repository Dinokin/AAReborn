using System.Globalization;
using System.Text;

internal readonly record struct NpcCandidate(int Seat, int Room);
internal readonly record struct NpcPlan(
    int Action,
    int? TargetSeat,
    int Room,
    int? AboutSeat = null);

internal sealed partial class NpcPlanner(
    Func<int> draw,
    Func<int, bool>? hasVisitedClassroom = null,
    CampusSchoolDay? schoolDay = null,
    Func<bool>? canPromptPublicSlap = null)
{
    private const string Tables = "jg2p00_00_00";
    private const int AttemptsPerUpdate = 256;
    private static readonly float NativeUnit = BitConverter.Int32BitsToSingle(0x38000100);
    private readonly record struct ActionColumns(
        int Action,
        int Recipient,
        int? About,
        int? AboutSelf);

    private readonly float[][] _branch = ReadTable("03_00");
    private readonly float[][] _passive = ReadTable("04_00");
    private readonly float[][] _rooms = ReadTable("04_01");
    private readonly float[][] _groupFactors = ReadTable("05_00");
    private readonly int[][] _groups = ReadTable("05_01").Select(
        row => row
        .Where(
            value => value == (int)value && IsOrdinary((int)value))
        .Select(
            value => (int)value)
            .Distinct()
            .ToArray()).ToArray();
    private readonly float[][] _actionFactors = ReadTable("05_02");
    private readonly float[][] _targetFactors = ReadTable("05_03");
    private readonly Dictionary<int, ActionColumns> _columns = ReadColumns();
    private readonly Dictionary<int, byte> _pendingRetries = [];

    internal void ResetRetries()
    {
        _pendingRetries.Clear();
    }

    internal NpcPlan? Plan(
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> candidates,
        CampusSocialState social,
        IReadOnlyList<NpcCandidate>? aboutCandidates = null)
    {
        if (!details.Roster.TryGetValue(actorSeat, out var member))
        {
            _pendingRetries.Remove(actorSeat);

            return null;
        }

        var targets = candidates.Where(
            candidate => candidate.Seat != actorSeat &&
            candidate.Room is >= 0 and < 40 &&
            MaySelectOrdinaryCandidate(actorSeat, candidate.Seat, details) &&
            details.Roster.ContainsKey(candidate.Seat))
            .OrderBy(
                candidate => candidate.Seat)
            .ToArray();
        int sociability = Math.Clamp(social.Sociability(actorSeat), 0, 4);
        int mood = Mood(actorSeat, social);
        byte retry = _pendingRetries.GetValueOrDefault(actorSeat);
        // 578080 retries both planners until success, incrementing an unsigned byte.
        // A degenerate/modded table can never succeed: yield one complete byte cycle
        // cooperatively, retaining state and probabilities instead of forcing passive.
        for (int index = 0; index < AttemptsPerUpdate; index++, retry = unchecked((byte)(retry + 1)))
        {
            NpcPlan? selected;
            if (Pick(
                new[] { (0, BranchWeight(
                    0,
                    retry,
                    actorSeat,
                    actorRoom,
                    period,
                    details,
                    aboutCandidates ?? candidates,
                    social)),
                    (1, BranchWeight(
                        1,
                        retry,
                        actorSeat,
                        actorRoom,
                        period,
                        details,
                        aboutCandidates ?? candidates,
                        social)) },
                out _,
                drawWhenEmpty: true,
                fallback: 0) == 1)
            {
                selected = TryTargeted(
                    actorSeat,
                    actorRoom,
                    period,
                    mood,
                    sociability,
                    details,
                    targets,
                    aboutCandidates ?? targets,
                    social);
                // 579E1D ages selection history before checking whether the targeted attempt succeeded.
                social.AgeSelectionHistory(actorSeat);
            }
            else
            {
                selected = PlanPassive(
                    actorSeat,
                    actorRoom,
                    period,
                    details,
                    member,
                    aboutCandidates ?? candidates,
                    sociability,
                    mood,
                    social);
            }

            if (selected is { } plan)
            {
                _pendingRetries.Remove(actorSeat);

                return plan;
            }
        }
        _pendingRetries[actorSeat] = retry;

        return null;

    }

    private float BranchWeight(
        int column,
        int retry,
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> population,
        CampusSocialState social)
    {
        int sociability = Math.Clamp(social.Sociability(seat), 0, 4);
        int mood = Mood(seat, social);
        bool ready = UniformReady(seat, period, details);
        var nearby = population.Where(
            candidate => candidate.Seat != seat && candidate.Room == room).ToArray();
        bool waiting = social.HasOutgoingRoomReservation(seat, room);
        bool reservedPersonPresent = social.OutgoingRoomReservationSeats(seat, room)
            .Any(
                other => population.Any(
                    candidate => candidate.Seat == other && candidate.Room == room));
        float weight = Factor(_branch, 0, column) *
            Factor(_branch, 1 + sociability, column) * Factor(_branch, 6 + mood, column);

        void MultiplyFactor(int row, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            weight *= Factor(_branch, row, column);
        }
        MultiplyFactor(15, social.HasAnyRoomReservation(seat) && !social.HasRoomReservation(seat, room));
        if (waiting)
        {
            MultiplyFactor(16, !reservedPersonPresent);
        }

        if (details.Weekday == DayOfWeek.Sunday && period == CampusPeriod.BeforeClass &&
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.HasDatePromise(seat, other)))
        {
            MultiplyFactor(room == 39 ? 18 : 17, true);
        }

        MultiplyFactor(
            19,
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.HasLover(seat, other)) &&
            nearby.Any(
                target => !social.HasLover(seat, target.Seat)));
        MultiplyFactor(
            20,
            nearby.Any(
                target => Affinity(seat, target.Seat, social) == 0));
        MultiplyFactor(
            21,
            nearby.Any(
                target => Affinity(seat, target.Seat, social) < 2));
        MultiplyFactor(22, nearby.Length == 1);
        MultiplyFactor(
            23,
            Enumerable.Range(0, ClassSaves.SeatCount).All(
                other =>
            social.RelationshipCount(seat, other, 0) == 0 && social.RelationshipCount(seat, other, 1) == 0));
        if (retry > 0)
        {
            MultiplyFactor(23 + Math.Min(retry, 3), true);
        }

        if (social.History(seat, 20).LastOrDefault(
            entry => entry.Class < 3) is { } latest)
        {
            MultiplyFactor(latest.Value < 3 ? 27 : 28, true);
        }

        MultiplyFactor(29, !ready);
        weight = Apply(
            weight,
            _branch,
            30,
            column,
            waiting && reservedPersonPresent);
        weight = Apply(
            weight,
            _branch,
            31,
            column,
            period == CampusPeriod.Evening && !ready && social.PeriodSentAttempts(seat) >= 3);
        weight = Apply(
            weight,
            _branch,
            32,
            column,
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.RecentRefusals(other, seat, 27) != 0));
        weight = Apply(
            weight,
            _branch,
            33,
            column,
            details.Weekday != DayOfWeek.Sunday && period == CampusPeriod.Evening && ready &&
            Enumerable.Range(28, 3).Any(
                action => social.PeriodConversationAcceptances(seat, action, sent: false) != 0 ||
                social.PeriodConversationAcceptances(seat, action, sent: true) != 0));
        int refusals = social.PeriodSentRefusals(seat);
        if (refusals >= 6)
        {
            weight *= Factor(_branch, refusals >= 31 ? 39 : 34 + (refusals - 6) / 5, column);
        }

        return weight;
    }

    private NpcPlan? TryTargeted(
        int seat,
        int room,
        CampusPeriod period,
        int mood,
        int sociability,
        ClassData details,
        NpcCandidate[] targets,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        // 579A30 draws a group, an action, and a recipient. Action and recipient have separate acceptance rolls.
        // 57A090 weighs every group before57A3E0 filters its actions. An empty
        // selected group fails its action draw and participates in the retry loop.
        int group = Pick(
            Enumerable.Range(0, _groups.Length)
            .Select(
                index => (index, GroupWeight(
                    index,
                    seat,
                    room,
                    period,
                    mood,
                    sociability,
                    details,
                    targets,
                    social))),
            out _,
            lastAtBoundary: true,
            drawWhenEmpty: true,
            fallback: 0);
        if ((uint)group >= _groups.Length)
        {
            return null;
        }

        var actionWeights = _groups[group].Where(IsEnabled)
            .Select(
                id => (Id: id, Weight: ActionWeight(
                    id,
                    seat,
                    room,
                    period,
                    mood,
                    details,
                    targets,
                    subjects,
                    social)))
            .ToArray();
        int action = Pick(actionWeights, out float actionWidth, drawWhenEmpty: true);
        if (action < 0 || !Accepted(actionWidth))
        {
            return null;
        }

        var columns = _columns[action];
        bool groupAction = CampusGroupRules.Supports(action);
        var recipientTargets = action is 106 or 107 ? subjects.Where(
            target => target.Seat != seat &&
            target.Room is >= 0 and < 40 && details.Roster.ContainsKey(target.Seat) &&
            MaySelectOrdinaryCandidate(seat, target.Seat, details))
            .OrderBy(
                target => target.Seat)
            .ToArray() : targets;
        var recipientWeights = recipientTargets.Where(
            target => groupAction || CanTarget(target))
            .Select(
                target => (Id: target.Seat, Weight: RecipientWeightInWorld(
                    action,
                    columns.Recipient,
                    seat,
                    target,
                    null,
                    period,
                    mood,
                    details,
                    social,
                    room,
                    subjects)))
            .ToArray();
        int recipient = Pick(recipientWeights, out float recipientWidth, drawWhenEmpty: true);
        if (recipient < 0 || !Accepted(recipientWidth))
        {
            return null;
        }

        if (groupAction && action != 61)
        {
            int destination = CampusGroupRules.Destination(action, seat, details);

            return destination is >= 0 and < 40 && targets.Any(
                target => CampusGroupRules.CanInvite(
                    action,
                    seat,
                    room,
                    target,
                    details,
                    includeManualPlayer: !Setting("pc_auto_mode")))
                ? new NpcPlan(action, null, destination) : null;
        }

        int? about = null;
        if (columns.About is { } aboutColumn)
        {
            var others = subjects.Where(
                candidate => candidate.Seat != recipient && candidate.Seat != seat &&
                candidate.Room is >= 0 and < 40 && details.Roster.ContainsKey(candidate.Seat));
            if (columns.AboutSelf is not null)
            {
                others = others.Append(new NpcCandidate(seat, room));
            }

            int chosen = Pick(
                others.OrderBy(
                    candidate => candidate.Seat)
                .Select(
                    candidate => (candidate.Seat, RecipientWeightInWorld(
                        action,
                        candidate.Seat == seat ? columns.AboutSelf!.Value : aboutColumn,
                        seat,
                        candidate,
                        recipient,
                        period,
                        mood,
                        details,
                        social,
                        room,
                        subjects))),
                out _,
                lastAtBoundary: true,
                drawWhenEmpty: true);
            if (chosen < 0 || !groupAction && !(action == 35
                    ? social.CanResolveConflict(
                        action,
                        seat,
                        recipient,
                        chosen)
                    : social.CanAttemptAbout(
                        action,
                        seat,
                        recipient,
                        chosen)))
            {
                return null;
            }

            about = chosen;
        }
        // 517F10 writes the second selector output into A.38 for the introduction task.
        if (action == 61)
        {
            return new NpcPlan(
                action,
                null,
                room,
                about);
        }

        return new NpcPlan(
            action,
            recipient,
            recipientTargets.First(
                target => target.Seat == recipient).Room,
            about);

        bool CanTarget(NpcCandidate target)
        {
            return action switch
            {
                106 or 107 => true, //579A30 emits one-sided movement tasks, with no social response.
                33 => social.CanResolveConflict(action, seat, target.Seat) && !social.HasFightIgnoreHistory(target.Seat, seat),
                35 or 37 => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) &&
                    social.CanPlanPublicCommand(action, seat, target.Seat),
                34 => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) && social.CanResolvePublicFight(seat, target.Seat),
                39 or 40 or 42 or 43 => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) &&
                    social.CanResolveNpcRomance(
                        action,
                        seat,
                        target.Seat,
                        details,
                        target.Room),
                >= 44 and <= 46 => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) &&
                    social.CanResolvePublicAffection(action, seat, target.Seat),
                84 or 85 or 86 or 91 => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) &&
                    social.CanResolveAutomaticAlias(action, seat, target.Seat),
                83 => target.Seat == details.PlayerSeat && !Setting("pc_auto_mode")
                    ? canPromptPublicSlap?.Invoke() == true && social.CanBeginManualPublicSlap(seat, target.Seat)
                    : social.CanResolvePublicSlap(seat, target.Seat),
                >= 27 and <= 30 => (target.Seat != details.PlayerSeat || Setting("pc_auto_mode")) && social.CanAttempt(action, seat, target.Seat),
                81 or 82 => social.CanPlanSpecialAttack(
                    action,
                    seat,
                    target.Seat,
                    details.Weekday,
                    period),
                41 => social.CanResolveRomance(
                    action,
                    seat,
                    target.Seat,
                    details,
                    target.Room),
                _ when CampusSocialState.IsEncounterConversation(action) => social.CanResolveConflict(action, seat, target.Seat),
                _ => social.CanAttempt(action, seat, target.Seat),
            };
        }

        bool IsEnabled(int id)
        {
            if (!_columns.ContainsKey(id))
            {
                return false;
            }

            if (CampusGroupRules.Supports(id))
            {
                return !Setting("disable_everyone_actions");
            }

            if (CampusSocialState.IsEncounterConversation(id))
            {
                return IsEncounterEnabled(id);
            }

            switch (id)
            {
                case 33:
                    return !Setting("disable_insults_and_rumors");
                case 34 or 83:
                    return !Setting("disable_violence");
                case 35 or 37:
                    return !Setting("disable_commands");
                case (int)CampusAction.RecruitToClub:
                    return !Setting("disable_club_invitations");
                case (int)CampusAction.AskToBeLovers:
                    return !Setting("disable_ask_to_be_lover");
                case (int)CampusAction.BreakUp:
                    return !Setting("disable_breakup");
                case >= 44 and <= 46:
                    return !Setting("disable_close_contact");
                case 84 or 85 or 86:
                    bool closeContactEnabled = !Setting("disable_close_contact");
                    bool departureEnabled = id != 85 || !Setting("prevent_npc_going_home");

                    return closeContactEnabled && departureEnabled;
                case 81 or 82:
                    foreach (var candidate in targets)
                    {
                        if (social.CanPlanSpecialAttack(
                            id,
                            seat,
                            candidate.Seat,
                            details.Weekday,
                            period))
                        {
                            return true;
                        }
                    }

                    return false;
                case (int)CampusAction.InviteOnDate or (int)CampusAction.Confess or 91 or 106 or 107:
                    return true;
                default:
                    bool supported = social.SupportsAction(id);
                    bool blockedRumor = id == 13 && Setting("disable_insults_and_rumors");

                    return supported && !blockedRumor;
            }
        }
    }

    private NpcPlan? PlanPassive(
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        RosterMember member,
        IReadOnlyList<NpcCandidate> candidates,
        int sociability,
        int mood,
        CampusSocialState social)
    {
        int clubRoom = CampusSchedule.ActivityRoom(CampusPeriod.ClubActivity, details, member) ?? 29;
        // 585C00/585D80: prepare, wander, train, or leave. Readiness is reset each period.
        int operation = Pick(new[]
        {
            (0, schoolDay is null ? 0 : OperationWeight(
                0,
                seat,
                room,
                period,
                details,
                candidates,
                mood,
                social)),
            (1, OperationWeight(
                1,
                seat,
                room,
                period,
                details,
                candidates,
                mood,
                social)),
            (2, Setting("disable_training_study_and_clubs") ? 0 : OperationWeight(
                2,
                seat,
                room,
                period,
                details,
                candidates,
                mood,
                social)),
            (3, schoolDay is null || Setting("prevent_npc_going_home") ? 0 : OperationWeight(
                3,
                seat,
                room,
                period,
                details,
                candidates,
                mood,
                social)),
        });
        if (operation < 0)
        {
            return null;
        }

        if (operation == 0)
        {
            return new(105, null, 4 + member.Gender);
        }

        if (operation == 3)
        {
            return new(-1, null, 43 + member.Gender);
        }

        if (operation == 2)
        {
            int exercise = Pick(
                Enumerable.Range(0, 3).Select(
                    kind => (kind, TrainingWeight(
                        kind,
                        seat,
                        details,
                        social))));

            // 585C00 uses the final else for selector result2 and failure-1 alike.
            return new(exercise == 0 ? 108 : exercise == 1 ? 109 : 110, null,
                exercise == 0 ? 18 : exercise == 1 ? 29 : clubRoom);
        }

        // 586980 weighs all40 public rooms. Gender changes04_01 factors rather
        // than hard-excluding the other changing/bathroom rooms.
        int destination = Pick(
            Enumerable.Range(0, 40)
            .Select(
                id => (id, RoomWeight(
                    id,
                    seat,
                    room,
                    period,
                    details,
                    candidates,
                    sociability,
                    mood,
                    social))));

        return new(-1, null, destination < 0 ? room : destination);

    }

    private float OperationWeight(
        int column,
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> population,
        int mood,
        CampusSocialState social)
    {
        var member = details.Roster[seat];
        int category = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        bool ready = UniformReady(seat, period, details);
        bool sunday = details.Weekday == DayOfWeek.Sunday;
        bool[] encouraged = Enumerable.Range(5, 3)
            .Select(
                action =>
            social.DailyConversationAcceptances(seat, action, sent: false) != 0)
            .ToArray();
        float weight = Factor(_passive, 0, column) * Factor(_passive, 1 + mood, column);
        weight = Apply(
            weight,
            _passive,
            10,
            column,
            social.HasTrait(seat, 14));
        weight = Apply(
            weight,
            _passive,
            11,
            column,
            social.HasTrait(seat, 29));
        weight = Apply(
            weight,
            _passive,
            12,
            column,
            period != CampusPeriod.Evening);
        weight *= Factor(_passive, ready ? 14 : 13, column);

        void MultiplyFactor(int row, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            weight *= Factor(_passive, row, column);
        }
        MultiplyFactor(
            15,
            encouraged.Any(
                value => value));
        MultiplyFactor(16, social.HasAnyRoomReservation(seat));
        MultiplyFactor(
            17,
            sunday && period == CampusPeriod.BeforeClass &&
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.HasDatePromise(seat, other)));
        if (period == CampusPeriod.Evening)
        {
            if (!sunday && population.Count(
                candidate => candidate.Room is 43 or 44) >= details.Roster.Count / 2)
            {
                MultiplyFactor(18, true);
            }

            var strong = population.Where(
                candidate => social.RelationshipLevel(seat, candidate.Seat, 0) == 0 ||
                social.RelationshipLevel(seat, candidate.Seat, 1) == 0).ToArray();
            var moderate = population.Where(
                candidate => social.RelationshipLevel(seat, candidate.Seat, 0) == 1 ||
                social.RelationshipLevel(seat, candidate.Seat, 1) == 1).ToArray();
            MultiplyFactor(
                19,
                strong.Length + moderate.Length > 0 &&
                strong.Concat(moderate).All(
                    candidate => candidate.Room is 43 or 44));
            MultiplyFactor(
                20,
                strong.Any(
                    candidate => candidate.Room is not (43 or 44)));
            MultiplyFactor(
                21,
                moderate.Any(
                    candidate => candidate.Room is not (43 or 44)));
        }
        MultiplyFactor(22, room == 4 + member.Gender || room == 6 + member.Gender);
        MultiplyFactor(
            23,
            sunday && period == CampusPeriod.Evening && social.History(seat, 20).Any(
                entry => entry.Class < 3));
        for (int kind = 0; kind < 2; kind++)
        {
            if (encouraged[kind])
            {
                weight *= Factor(_passive, 24 + kind, column);
            }
        }

        MultiplyFactor(26, encouraged[2]);
        MultiplyFactor(27, seat == 24);
        MultiplyFactor(
            28,
            !sunday && population.Any(
                candidate => candidate.Seat != seat &&
            social.HasLover(seat, candidate.Seat) && candidate.Room is not (43 or 44)));
        int attempts = social.PeriodSentAttempts(seat);
        if (period == CampusPeriod.Evening)
        {
            MultiplyFactor(29, !ready && attempts >= 3);
            MultiplyFactor(
                30,
                ready && new[]
                {
                    28,
                    29,
                    30,
                    58,
                    59,
                    60
                }.Any(
                    action =>
                social.DailyConversationAcceptances(seat, action, sent: false) != 0 ||
                social.DailyConversationAcceptances(seat, action, sent: true) != 0));
        }
        if (category <= 4 && !ready && attempts < 3)
        {
            weight *= Factor(_passive, 31, column);
        }

        return NativeIntegerWeight(weight);
    }

    private float TrainingWeight(
        int column,
        int seat,
        ClassData details,
        CampusSocialState social)
    {
        // 586FF0 reads the first14 rows of the room table for training, too.
        var member = details.Roster[seat];
        int category = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        float weight = Factor(_rooms, 0, column);
        int week = Math.Max(details.CycleDay - 1, 0) / 7;
        if (week is 1 or 3 or 5)
        {
            weight *= Factor(_rooms, 1 + (week - 1) / 2, column);
        }

        weight *= Factor(_rooms, category < 5 ? 4 : category < 7 ? 5 : 6, column);
        for (int kind = 0; kind < 3; kind++)
        {
            if (social.DailyConversationAcceptances(seat, 5 + kind, sent: false) != 0)
            {
                weight *= Factor(_rooms, 7 + kind, column);
            }
        }

        for (int kind = 0; kind < 3; kind++)
        {
            weight = Apply(
                weight,
                _rooms,
                10 + kind,
                column,
                social.HasTrainingRecommendation(seat, kind));
        }

        return NativeIntegerWeight(Apply(
            weight,
            _rooms,
            13,
            column,
            social.HasTrait(seat, 29)));
    }

    private float RoomWeight(
        int id,
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        IReadOnlyList<NpcCandidate> candidates,
        int sociability,
        int mood,
        CampusSocialState social)
    {
        var member = details.Roster[seat];
        int gender = member.Gender;
        int clubRoom = CampusSchedule.ActivityRoom(CampusPeriod.ClubActivity, details, member) ?? 29;
        int category = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        bool ready = UniformReady(seat, period, details);
        bool empty = id != room && !candidates.Any(
            candidate => candidate.Room == id);
        int weekday = (int)details.Weekday;
        float weight = Factor(_rooms, 0, id);
        weight *= Factor(_rooms, seat == 24 ? 11 : weekday == 0 ? 10 : period == CampusPeriod.BeforeClass ? 1 : 1 + weekday, id);
        // 586BD6 calls51A500(room,1), then selects each reserved/unreserved
        // pair by actor gender. Both request vectors1AC and1CC participate.
        weight *= Factor(_rooms, (social.HasRoomReservation(seat, id) ? 13 : 15) + gender, id);
        weight = Apply(
            weight,
            _rooms,
            17,
            id,
            weekday == 0 && period == CampusPeriod.BeforeClass &&
            Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.HasDatePromise(seat, other)));
        weight = Apply(
            weight,
            _rooms,
            18,
            id,
            social.HasTrait(seat, 23));
        weight = Apply(
            weight,
            _rooms,
            19,
            id,
            social.HasTrait(seat, 29));
        weight = Apply(
            weight,
            _rooms,
            20,
            id,
            room == 4 + gender);
        weight = Apply(
            weight,
            _rooms,
            21,
            id,
            room == 6 + gender);
        weight = Apply(
            weight,
            _rooms,
            22,
            id,
            room == 20 + gender);
        if (id == clubRoom && period is CampusPeriod.BeforeClass or CampusPeriod.Evening)
        {
            weight *= Factor(_rooms, period == CampusPeriod.BeforeClass ? 23 : 24, id);
        }

        if (sociability <= 1 && empty)
        {
            weight *= Factor(_rooms, 25 + sociability, id);
        }

        if (social.HasTrait(seat, 31) && mood == 6 && period == CampusPeriod.Evening)
        {
            weight *= Factor(_rooms, empty ? 28 + gender : 27, id);
        }

        weight *= Factor(_rooms, 32 + gender, id);
        weight = Apply(
            weight,
            _rooms,
            34 + gender,
            id,
            social.HasTrait(seat, 32));
        if (weekday != 0 && period is CampusPeriod.BeforeClass or CampusPeriod.Evening)
        {
            weight *= Factor(_rooms, (category >= 5 ? 36 : !ready ? 38 : 40) +
                (period == CampusPeriod.Evening ? 1 : 0), id);
        }

        weight = Apply(
            weight,
            _rooms,
            42,
            id,
            social.History(seat, 30).Any(
                entry => entry.Class < 2 && entry.Value == 1));

        return NativeIntegerWeight(weight);
    }

    private static int Affinity(int seat, int other, CampusSocialState social)
    {
        return Math.Min(social.RelationshipLevel(seat, other, 0), social.RelationshipLevel(seat, other, 1));
    }

    private static int OrientationPair(int seat, bool sameGender, CampusSocialState social)
    {
        return social.Orientation(seat) switch
        {
            0 => sameGender ? -1 : 1,
            1 => sameGender ? 0 : 1,
            2 => 1,
            3 => sameGender ? 1 : 0,
            4 => sameGender ? 1 : -1,
            _ => 0,
        };
    }

    private static int Mood(int seat, CampusSocialState social)
    {
        return Setting("everyone_in_mood") ? 6 : Math.Clamp(social.Mood(seat), 0, 8);
    }

    private bool HasVisitedClassroom(int seat, int room)
    {
        return room == 19 || hasVisitedClassroom?.Invoke(seat) == true;
    }

    private static bool Setting(string key)
    {
        return GameSettings.Instance?.GetValue("additional", key).AsBool() == true;
    }

    private bool Accepted(float weight)
    {
        // 57A3E0/579A30 draw before rejecting a selected zero-width interval.
        float roll = draw() * NativeUnit * 100;

        // 57A940..57A958 rejects zero, then rejects only width < roll.
        // Its unordered comparison is distinct from a positive-width gate.
        return weight != 0 && !(roll > weight);
    }

    private int Pick(IEnumerable<(int Id, float Weight)> candidates, bool lastAtBoundary = false)
    {
        return Pick(candidates, out _, lastAtBoundary);
    }

    private int Pick(
        IEnumerable<(int Id, float Weight)> candidates,
        out float selectedWidth,
        bool lastAtBoundary = false,
        bool drawWhenEmpty = false,
        int fallback = -1)
    {
        selectedWidth = 0;
        var choices = candidates.Where(
            item => item.Weight > 0).ToArray();
        if (choices.Length == 0)
        {
            if (drawWhenEmpty)
            {
                _ = draw();
            }

            return fallback;
        }
        float total = 0;
        foreach (var item in choices)
        {
            total += item.Weight;
        }

        float threshold = draw() * NativeUnit * total;
        float end = 0;
        int selected = fallback;
        foreach (var item in choices)
        {
            float start = end;
            end += item.Weight;
            if (!(threshold >= start && threshold <= end))
            {
                continue;
            }
            // 57A3E0/579A30 accept against the stored float interval's width.
            selectedWidth = end - start;
            if (!lastAtBoundary)
            {
                return item.Id;
            }

            selected = item.Id;
        }

        return selected;
    }

    private static float NativeIntegerWeight(float weight)
    {
        return CampusAiMath.RoundWeight(weight);
    }

    private static float Apply(
        float weight,
        float[][] table,
        int row,
        int column,
        bool enabled)
    {
        return enabled ? weight * Factor(table, row, column) : weight;
    }

    private static float Factor(float[][] table, int row, int column)
    {
        return (uint)row < table.Length && (uint)column < table[row].Length ? table[row][column] : 0;
    }

    private static bool IsOrdinary(int action)
    {
        return CampusSocialState.IsEncounterConversation(action) ||
        action is >= 0 and <= 31 or 33 or 34 or 35 or 37 or >= 39 and <= 46 or >= 53 and <= 61 or 81 or 82 or 83 or 84 or 85 or 86 or 91 or 106 or 107;
    }

    private static Dictionary<int, ActionColumns> ReadColumns()
    {
        var rows = ReadTable("05_08");
        var columns = new Dictionary<int, ActionColumns>();
        for (int ordinal = 0; ordinal < rows.Length; ordinal++)
        {
            var row = rows[ordinal];
            if (row.Length < 3 || row[0] != (int)row[0] || !IsOrdinary((int)row[0]) || row[1] is not (0 or 1 or 2))
            {
                continue;
            }

            int count = (int)row[1] + 1;
            if (row.Length < count + 2 || row.Skip(2)
                .Take(count)
                .Any(
                    value => value is < 0 or >= 109 || value != (int)value))
            {
                continue;
            }

            columns.TryAdd((int)row[0], new ActionColumns(
                ordinal,
                (int)row[2],
                count > 1 ? (int)row[3] : null,
                count > 2 ? (int)row[4] : null));
        }

        return columns;
    }

    private static float[][] ReadTable(string suffix)
    {
        var bytes = Assets.Instance.ReadMember(Tables, $"jg2_01_{suffix}.lst");

        return bytes is null ? [] : Encoding.ASCII.GetString(bytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(
                line => line.TrimEnd('\r', '\t')
                    .Split('\t')
                    .Select(
                        cell =>
                float.TryParse(
                    cell,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float value) && float.IsFinite(value)
                    ? value : -1)
                    .ToArray())
            .ToArray();
    }
}
