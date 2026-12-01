using AAReborn.Characters;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Campus;

internal enum CampusPeriod
{
    BeforeClass = 1,
    Homeroom = 2,
    MorningLessons = 3,
    Lunch = 4,
    AfternoonLessons = 5,
    BeforeClubs = 6,
    ClubActivity = 7,
    Evening = 8,
    Home = 9,
    Exam = 11,
}

internal sealed record CampusSundayArrival(ClassData Details, CampusPeriod Period, Func<IEnumerable<int>>? ReadPresentSeats = null);

internal static class CampusSchedule
{
    internal const int ExamIntervalDays = 14;
    private const int ClubCategoryCount = 8;
    private const int SundayArrivalLotteryTickets = 100;
    private const int SundayLoveAxis = 0;
    private const int SundayLikeAxis = 1;
    private const int SundayHighRelationshipLevel = 0;
    private const int SundayMiddleRelationshipLevel = 1;
    private const int SundayStrongLoveTickets = 10;
    private const int SundayModerateLoveTickets = 7;
    private const int SundayStrongLikeTickets = 5;
    private const int SundayModerateLikeTickets = 3;
    private const int SundayDateArrivalChance = 70;
    private const int FirstShiftedCostAction = 32;
    private const int SpecialDoorCommandCostRow = 49;
    private const int FirstGroupCostAction = 116;
    private const int SecondGroupCostAction = (int)CampusAction.GroupEncounter;
    private const int GroupCommandCostOffset = 48;
    private static readonly int[] ClubRooms =
    [
        (int)CampusRoom.AthleticField,
        (int)CampusRoom.Pool,
        (int)CampusRoom.BallSportsFacility,
        (int)CampusRoom.Gymnasium,
        (int)CampusRoom.MartialArtsHall,
        (int)CampusRoom.ArtRoom,
        (int)CampusRoom.JapaneseStyleRoom,
        (int)CampusRoom.MultipurposeRoom
    ];

    internal static bool SundayWantsToArrive(int actorSeat, CampusSocialState social, Func<int> draw, CampusSundayArrival context)
    {
        // 55DE30 reads native 6C4; the social actor maps serialized sociability at 69B.
        var member = context.Details.Roster[actorSeat];
        if (member.NativeCard is null)
        {
            return false;
        }

        int sociability = social.Sociability(actorSeat);
        ReadOnlySpan<int> rates = [10, 25, 40, 55, 70];
        if ((uint)sociability >= rates.Length)
        {
            return false;
        }

        if (SundayLottery(
            rates[sociability],
            draw))
        {
            return true;
        }

        if (context.ReadPresentSeats is null)
        {
            return false;
        }
        bool hasCompany = false;
        int arrivalTicketCount = 0;
        foreach (int presentSeat in context.ReadPresentSeats())
        {
            hasCompany = true;
            arrivalTicketCount += social.RelationshipLevel(actorSeat, presentSeat, SundayLoveAxis) switch
            {
                SundayHighRelationshipLevel => SundayStrongLoveTickets,
                SundayMiddleRelationshipLevel => SundayModerateLoveTickets,
                _ => 0
            };
            arrivalTicketCount += social.RelationshipLevel(actorSeat, presentSeat, SundayLikeAxis) switch
            {
                SundayHighRelationshipLevel => SundayStrongLikeTickets,
                SundayMiddleRelationshipLevel => SundayModerateLikeTickets,
                _ => 0
            };
        }
        if (!hasCompany)
            return false;

        if (arrivalTicketCount >= SundayArrivalLotteryTickets || SundayLottery(
            arrivalTicketCount,
            draw))
        {
            return true;
        }

        // 5199A0 checks either date-promise vector; this third roll is morning-only.
        return context.Period == CampusPeriod.BeforeClass &&
            context.Details.Roster.Keys.Any(
                datePartnerSeat => social.HasDatePromise(actorSeat, datePartnerSeat)) && SundayLottery(
                    SundayDateArrivalChance,
                    draw);
    }

    private static bool SundayLottery(int chance, Func<int> draw)
    {
        var tickets = Enumerable.Range(0, SundayArrivalLotteryTickets)
            .Select(
                ticketIndex => ticketIndex < chance)
            .ToArray();
        CampusRandom.Shuffle(tickets, draw);

        int ticket = draw() % SundayArrivalLotteryTickets;

        return tickets[ticket];
    }

    internal static CampusPeriod SkipClassDestination(CampusPeriod period)
    {
        return period switch
        {
            CampusPeriod.BeforeClass => CampusPeriod.Lunch,
            CampusPeriod.Lunch => CampusPeriod.BeforeClubs,
            CampusPeriod.BeforeClubs or CampusPeriod.Evening or CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.AfternoonLessons or CampusPeriod.ClubActivity or CampusPeriod.Home or CampusPeriod.Exam => CampusPeriod.Evening,
            _ => throw new ArgumentOutOfRangeException(nameof(period)),
        };
    }

    internal static int? CommandCost(int action, IReadOnlyList<int> costs)
    {
        int costRow = action switch
        {
            >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome or >= (int)CampusAction.GoAway and <= (int)CampusAction.GatherAround => action,
            >= FirstShiftedCostAction and <= (int)CampusAction.FollowMe => action - 1,
            (int)CampusAction.SpecialDoorEncounter => SpecialDoorCommandCostRow,
            FirstGroupCostAction or SecondGroupCostAction => action - GroupCommandCostOffset,
            _ => -1,
        };

        return (uint)costRow < costs.Count ? costs[costRow] : null;
    }

    internal static int ClubRoomId(int actorSeat, ClassData details)
    {
        if (!details.Roster.TryGetValue(actorSeat, out var member) || (uint)member.Club >= details.Clubs.Count)
        {
            return ClubRooms[0];
        }

        int clubCategory = details.Clubs[member.Club].Category;

        return (uint)clubCategory < ClubRooms.Length ? ClubRooms[clubCategory] : ClubRooms[0];
    }

    internal static bool IsFreeTime(CampusPeriod period)
    {
        return period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs or CampusPeriod.Evening;
    }

    // The original day counter rolls over every 42 days. Every second Saturday has an exam.
    internal static CampusPeriod NextPeriod(CampusPeriod period, DayOfWeek weekday, int day, bool playerAbsent = false)
    {
        return (period, weekday) switch
        {
            (CampusPeriod.BeforeClass, DayOfWeek.Sunday) => CampusPeriod.Evening,
            (CampusPeriod.BeforeClass, >= DayOfWeek.Monday and <= DayOfWeek.Friday) when playerAbsent => CampusPeriod.MorningLessons,
            (CampusPeriod.Homeroom, DayOfWeek.Saturday) when IsExamDay(weekday, day) => CampusPeriod.Exam,
            (CampusPeriod.Lunch, DayOfWeek.Saturday) => CampusPeriod.ClubActivity,
            (CampusPeriod.Exam, _) => CampusPeriod.Evening,
            (CampusPeriod.BeforeClass or CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.Lunch or
                CampusPeriod.AfternoonLessons or CampusPeriod.BeforeClubs or CampusPeriod.ClubActivity or CampusPeriod.Evening or CampusPeriod.Home,
                DayOfWeek.Sunday or DayOfWeek.Monday or DayOfWeek.Tuesday or DayOfWeek.Wednesday or DayOfWeek.Thursday or DayOfWeek.Friday or DayOfWeek.Saturday) => period + 1,
            _ => period + 1,
        };
    }

    internal static bool IsExamDay(DayOfWeek weekday, int cycleDay)
    {
        return weekday == DayOfWeek.Saturday && cycleDay % ExamIntervalDays == 0;
    }

    internal static int? ActivityRoomId(CampusPeriod period, ClassData details, RosterMember player)
    {
        return period switch
        {
            CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.Exam => (int)CampusRoom.Classroom,
            CampusPeriod.AfternoonLessons => details.Weekday switch
            {
                DayOfWeek.Tuesday or DayOfWeek.Thursday => (int)CampusRoom.Pool,
                DayOfWeek.Wednesday => (int)CampusRoom.Gymnasium,
                DayOfWeek.Sunday or DayOfWeek.Monday or DayOfWeek.Friday or DayOfWeek.Saturday => (int)CampusRoom.AthleticField,
                _ => (int)CampusRoom.AthleticField,
            },
            CampusPeriod.ClubActivity when player.Club >= 0 && player.Club < details.Clubs.Count &&
                details.Clubs[player.Club].Category is >= 0 and < ClubCategoryCount => ClubRooms[details.Clubs[player.Club].Category],
            CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs or CampusPeriod.ClubActivity or
                CampusPeriod.Evening or CampusPeriod.Home => null,
            _ => null,
        };
    }
}
