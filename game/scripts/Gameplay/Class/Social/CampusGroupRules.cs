using AAReborn.Characters;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusGroupTask(
    int ActionId,
    int Initiator,
    int DestinationRoom,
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
        return clock >= (travelDeadline ?? Deadline) || arrived(Initiator) && Participants.All(
            arrived);
    }
}

internal sealed class CampusGroupRules
{
    private const int FirstGroupAction = 53;
    private const int GroupEncounterAction = 117;
    private const int GroupIntroductionAction = 61;
    private const int FirstGroupOutingAction = 58;
    private const int LastGroupOutingAction = 60;
    private const int PublicRoomCount = 40;
    private const int IntroductionMinimumRoster = 3;
    private const double GroupTravelTimeoutSeconds = 30;

    private static bool IsManualPlayer(int seat, ClassData details)
    {
        return seat == details.PlayerSeat &&
        !GameSession.EffectiveAutoPlayer;
    }

    internal static bool Supports(int action)
    {
        return action is >= FirstGroupAction and <= (int)CampusAction.GatherAround or GroupEncounterAction;
    }

    internal static bool SupportsPlayer(int action)
    {
        return Supports(action);
    }

    internal static bool UsesRoomArrival(int action)
    {
        return action is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupTakeRest;
    }

    internal static bool IsOuting(int action)
    {
        return action is >= FirstGroupOutingAction and <= LastGroupOutingAction;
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
            53 => (int)CampusRoom.Classroom,
            54 => (int)CampusRoom.Gymnasium,
            55 => CampusSchedule.ClubRoomId(initiatorSeat, details),
            56 => (int)CampusRoom.Cafeteria,
            57 => (int)CampusRoom.Courtyard,
            >= FirstGroupOutingAction and <= LastGroupOutingAction => (int)CampusRoom.Station,
            GroupIntroductionAction or (int)CampusAction.GatherAround or GroupEncounterAction => initiatorRoom,
            _ => -1,
        };
    }

    internal static bool InvitationReachesRoom(int action, int origin, int participantRoom, Func<int, int, bool>? reachable)
    {
        return action == (int)CampusAction.GatherAround ? reachable?.Invoke(origin, participantRoom) == true : participantRoom == origin;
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
        initiatorSeat != candidate.Seat && (!IsManualPlayer(candidate.Seat, details) || includeManualPlayer) &&
        InvitationReachesRoom(action, initiatorRoom, candidate.Room, reachable) &&
        candidate.Room is >= 0 and < PublicRoomCount &&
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
        int destinationRoom = Destination(
            action,
            initiatorSeat,
            details,
            initiatorRoom);
        if (!CampusSchedule.IsFreeTime(period) || destinationRoom is not (>= 0 and < PublicRoomCount) ||
            action == 56 && period != CampusPeriod.Lunch || action == 57 && period != CampusPeriod.BeforeClubs ||
            action == GroupIntroductionAction && (details.Roster.Count < IntroductionMinimumRoster || subjectSeat is not { } subject ||
                subject == initiatorSeat || !details.Roster.ContainsKey(subject)))
        {
            return null;
        }

        // 5A8F50 excludes the person being introduced. 5A91B0 checks direct room exits for Gather Around.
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
            .Where(
                candidate => !social.AiActivity(candidate.Seat).IsLunchWithdrawn)
            .Select(
                candidate => candidate.Seat)
            .ToHashSet();
        // 55BA10 gives the task the roster vector, not the single seat selected by the planner.
        var participants = details.Roster.Keys.Where(
            eligible.Contains)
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
        if (participants.Length == 0 && !IsManualPlayer(initiatorSeat, details) && action is not (GroupIntroductionAction or (int)CampusAction.GatherAround or GroupEncounterAction))
        {
            return null;
        }
        double deadline = clock + GroupTravelTimeoutSeconds;

        return new CampusGroupTask(
            action,
            initiatorSeat,
            destinationRoom,
            participants,
            deadline)
        {
            SubjectSeat = subjectSeat
        };
    }
}
