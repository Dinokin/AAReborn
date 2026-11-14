internal enum CampusPeriod
{
    BeforeClass = 1,
    Homeroom,
    MorningLessons,
    Lunch,
    AfternoonLessons,
    BeforeClubs,
    ClubActivity,
    Evening,
    Home,
    Exam = 11,
}

internal static class CampusSchedule
{
    private static readonly int[] ClubRooms = [29, 28, 30, 32, 31, 33, 35, 34];

    internal static int ClubRoom(int seat, ClassData details)
    {
        if (!details.Roster.TryGetValue(seat, out var member) || (uint)member.Club >= details.Clubs.Count)
        {
            return ClubRooms[0];
        }

        int category = details.Clubs[member.Club].Category;

        return (uint)category < ClubRooms.Length ? ClubRooms[category] : ClubRooms[0];
    }

    internal static bool IsFreeTime(CampusPeriod period)
    {
        return period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs or CampusPeriod.Evening;
    }

    // The original day counter rolls over every 42 days. Every second Saturday has an exam.
    internal static CampusPeriod Next(CampusPeriod period, DayOfWeek weekday, int day)
    {
        return (period, weekday) switch
        {
            (CampusPeriod.BeforeClass, DayOfWeek.Sunday) => CampusPeriod.Evening,
            (CampusPeriod.Homeroom, DayOfWeek.Saturday) when day % 14 == 0 => CampusPeriod.Exam,
            (CampusPeriod.Lunch, DayOfWeek.Saturday) => CampusPeriod.ClubActivity,
            (CampusPeriod.Exam, _) => CampusPeriod.Evening,
            _ => period + 1,
        };
    }

    internal static int? ActivityRoom(CampusPeriod period, ClassData details, RosterMember player)
    {
        return period switch
        {
            CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.Exam => (int)CampusRoom.Classroom,
            CampusPeriod.AfternoonLessons => details.Weekday switch
            {
                DayOfWeek.Tuesday or DayOfWeek.Thursday => 28,
                DayOfWeek.Wednesday => 32,
                _ => 29,
            },
            CampusPeriod.ClubActivity when player.Club >= 0 && player.Club < details.Clubs.Count &&
                details.Clubs[player.Club].Category is >= 0 and < 8 => ClubRooms[details.Clubs[player.Club].Category],
            _ => null,
        };
    }
}
