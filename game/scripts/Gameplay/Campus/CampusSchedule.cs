using AAReborn.Characters;
using AAReborn.Gameplay.Class;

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
    Exam = 11
}

internal static class CampusSchedule
{
    internal const int ExamIntervalDays = 14;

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

    internal static CampusPeriod SkipClassDestination(CampusPeriod period)
    {
        return period switch
        {
            CampusPeriod.BeforeClass => CampusPeriod.Lunch,
            CampusPeriod.Lunch => CampusPeriod.BeforeClubs,
            CampusPeriod.BeforeClubs or CampusPeriod.Evening or CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.AfternoonLessons or CampusPeriod.ClubActivity or CampusPeriod.Home or CampusPeriod.Exam => CampusPeriod.Evening,
            _ => throw new ArgumentOutOfRangeException(nameof(period))
        };
    }

    internal static int ClubRoomId(int actorSeat, ClassData details)
    {
        if (!details.Roster.TryGetValue(actorSeat, out RosterMember? member) || (uint)member.Club >= details.Clubs.Count)
            return ClubRooms[0];

        int clubCategory = details.Clubs[member.Club].Category;

        return (uint)clubCategory < ClubRooms.Length ? ClubRooms[clubCategory] : ClubRooms[0];
    }

    internal static bool RequiresSundayStation(DayOfWeek weekday, CampusPeriod period) => weekday == DayOfWeek.Sunday && period == CampusPeriod.Evening;

    internal static bool IsFreeTime(CampusPeriod period) => period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs or CampusPeriod.Evening;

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
            (CampusPeriod.BeforeClass or CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.Lunch or CampusPeriod.AfternoonLessons or CampusPeriod.BeforeClubs or CampusPeriod.ClubActivity or CampusPeriod.Evening or CampusPeriod.Home, DayOfWeek.Sunday or DayOfWeek.Monday or DayOfWeek.Tuesday or DayOfWeek.Wednesday or DayOfWeek.Thursday or DayOfWeek.Friday or DayOfWeek.Saturday) => period + 1,
            _ => period + 1
        };
    }

    internal static bool IsExamDay(DayOfWeek weekday, int cycleDay) => weekday == DayOfWeek.Saturday && cycleDay % ExamIntervalDays == 0;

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
                _ => (int)CampusRoom.AthleticField
            },
            CampusPeriod.ClubActivity when player.Club >= 0 && player.Club < details.Clubs.Count && details.Clubs[player.Club].Category is >= 0 and < ClassData.ClubCount => ClubRooms[details.Clubs[player.Club].Category],
            CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs or CampusPeriod.ClubActivity or CampusPeriod.Evening or CampusPeriod.Home => null,
            _ => null
        };
    }
}