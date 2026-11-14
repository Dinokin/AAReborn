internal sealed record CampusGroupTask(
    int Action,
    int Initiator,
    int Room,
    IReadOnlyList<int> Participants,
    double Deadline)
{
    internal int? SubjectSeat
    {
        get; init;
    }
    internal IReadOnlyList<CampusEncounterRequest> Encounters
    {
        get;
        init;
    } = [];
    internal bool PlayerResponded
    {
        get; init;
    }

    internal bool IsComplete(double clock, Func<int, bool> arrived, double? travelDeadline = null)
    {
        return clock >= (travelDeadline ?? Deadline) || arrived(Initiator) && Participants.All(arrived);
    }
}

internal sealed class CampusGroupRules
{
    private static bool IsManualPlayer(int seat, ClassData details)
    {
        return seat == details.PlayerSeat &&
        !CampusSocialRules.AdditionalFlag("pc_auto_mode");
    }

    internal static bool Supports(int action)
    {
        return action is >= 53 and <= 62;
    }

    internal static bool SupportsPlayer(int action)
    {
        return Supports(action) || IsOuting(action) || action is 62 or 117;
    }

    internal static bool IsOuting(int action)
    {
        return action is >= 58 and <= 60;
    }

    internal static int Destination(
        int action,
        int initiatorSeat,
        ClassData details,
        int initiatorRoom = -1)
    {
        return action switch
        {
            // 59CCE0 requests one destination for the entire group. 4EC4C0 resolves the club room.
            53 => 19,
            54 => 32,
            55 => CampusSchedule.ClubRoom(initiatorSeat, details),
            56 => 38,
            57 => 25,
            >= 58 and <= 60 => 39,
            61 or 62 or 117 => initiatorRoom,
            _ => -1,
        };
    }

    internal static bool CanInvite(
        int action,
        int initiatorSeat,
        int initiatorRoom,
        NpcCandidate candidate,
        ClassData details,
        Func<int, int, bool>? reachable = null,
        bool includeManualPlayer = false)
    {
        return (Supports(action) || IsManualPlayer(initiatorSeat, details) && SupportsPlayer(action)) &&
        !(IsOuting(action) && !IsManualPlayer(initiatorSeat, details) && IsManualPlayer(candidate.Seat, details)) &&
        initiatorSeat != candidate.Seat && (!IsManualPlayer(candidate.Seat, details) || includeManualPlayer) &&
        (action == 62 && !IsManualPlayer(initiatorSeat, details)
            ? reachable?.Invoke(initiatorRoom, candidate.Room) == true
            : candidate.Room == initiatorRoom || action == 62 && reachable?.Invoke(initiatorRoom, candidate.Room) == true) &&
        candidate.Room is >= 0 and < 40 &&
        details.Roster.TryGetValue(initiatorSeat, out var initiator) &&
        details.Roster.TryGetValue(candidate.Seat, out var participant) &&
        (action != 55 || initiator.Club == participant.Club);
    }

    internal CampusGroupTask? Begin(
        int action,
        int initiatorSeat,
        int initiatorRoom,
        ClassData details,
        CampusPeriod period,
        IReadOnlyList<NpcCandidate> available,
        CampusSocialState social,
        Func<int> draw,
        double clock,
        int? subjectSeat = null,
        Func<int, int, bool>? reachable = null)
    {
        return BeginCore(
            action,
            initiatorSeat,
            initiatorRoom,
            details,
            period,
            available,
            social,
            draw,
            clock,
            subjectSeat,
            reachable,
            includeManualPlayer: false);
    }

    internal CampusGroupTask? BeginIncoming(
        int action,
        int initiatorSeat,
        int initiatorRoom,
        ClassData details,
        CampusPeriod period,
        IReadOnlyList<NpcCandidate> available,
        CampusSocialState social,
        Func<int> draw,
        double clock,
        int? subjectSeat,
        Func<int, int, bool>? reachable = null)
    {
        return BeginCore(
            action,
            initiatorSeat,
            initiatorRoom,
            details,
            period,
            available,
            social,
            draw,
            clock,
            subjectSeat,
            reachable,
            includeManualPlayer: true);
    }

    private static CampusGroupTask? BeginCore(
        int action,
        int initiatorSeat,
        int initiatorRoom,
        ClassData details,
        CampusPeriod period,
        IReadOnlyList<NpcCandidate> available,
        CampusSocialState social,
        Func<int> draw,
        double clock,
        int? subjectSeat,
        Func<int, int, bool>? reachable,
        bool includeManualPlayer)
    {
        int room = Destination(
            action,
            initiatorSeat,
            details,
            initiatorRoom);
        if (!CampusSchedule.IsFreeTime(period) || room is not (>= 0 and < 40) ||
            action == 56 && period != CampusPeriod.Lunch || action == 57 && period != CampusPeriod.BeforeClubs ||
            action == 61 && (details.Roster.Count < 3 || subjectSeat is not { } subject ||
                subject == initiatorSeat || !details.Roster.ContainsKey(subject)))
        {
            return null;
        }

        // 5A8F50 excludes the person being introduced and checks the room graph for Gather Around.
        var eligible = available.Where(
            candidate => candidate.Seat != subjectSeat &&
                CanInvite(
                    action,
                    initiatorSeat,
                    initiatorRoom,
                    candidate,
                    details,
                    reachable,
                    includeManualPlayer))
            .Select(
                candidate => candidate.Seat)
            .ToHashSet();
        // 55BA10 gives the task the roster vector, not the single seat selected by the planner.
        var participants = details.Roster.Keys.Where(eligible.Contains)
            .Where(
                seat => IsManualPlayer(seat, details) || social.AcceptGroup(
                    action,
                    initiatorSeat,
                    seat,
                    period,
                    details,
                    draw))
            .ToArray();

        // EveryOnePcActor plays its invitation even if the final participant list is empty.
        return participants.Length == 0 && !IsManualPlayer(initiatorSeat, details) && action is not (61 or 62 or 117) ? null :
            new CampusGroupTask(
                action,
                initiatorSeat,
                room,
                participants,
                clock + 30)
            {
                SubjectSeat = subjectSeat
            };
    }
}
