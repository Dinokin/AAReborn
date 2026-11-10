internal enum SchoolPeriod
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

internal static class SchoolSchedule
{
    private static readonly int[] ClubRooms = [29, 28, 30, 32, 31, 33, 35, 34];

    internal static int ClubRoom(int seat, ClassData details)
    {
        if (!details.Roster.TryGetValue(seat, out var member) || (uint)member.Club >= details.Clubs.Count)
            return ClubRooms[0];
        int category = details.Clubs[member.Club].Category;
        return (uint)category < ClubRooms.Length ? ClubRooms[category] : ClubRooms[0];
    }

    internal static bool IsFreeTime(SchoolPeriod period) =>
        period is SchoolPeriod.BeforeClass or SchoolPeriod.Lunch or SchoolPeriod.BeforeClubs or SchoolPeriod.Evening;

    // The original day counter rolls over every 42 days. Every second Saturday has an exam.
    internal static SchoolPeriod Next(SchoolPeriod period, DayOfWeek weekday, int day) => (period, weekday) switch
    {
        (SchoolPeriod.BeforeClass, DayOfWeek.Sunday) => SchoolPeriod.Evening,
        (SchoolPeriod.Homeroom, DayOfWeek.Saturday) when day % 14 == 0 => SchoolPeriod.Exam,
        (SchoolPeriod.Lunch, DayOfWeek.Saturday) => SchoolPeriod.ClubActivity,
        (SchoolPeriod.Exam, _) => SchoolPeriod.Evening,
        _ => period + 1,
    };

    internal static int? ActivityRoom(SchoolPeriod period, ClassData details, RosterMember player) => period switch
    {
        SchoolPeriod.Homeroom or SchoolPeriod.MorningLessons or SchoolPeriod.Exam => 19,
        SchoolPeriod.AfternoonLessons => details.Weekday switch
        {
            DayOfWeek.Tuesday or DayOfWeek.Thursday => 28,
            DayOfWeek.Wednesday => 32,
            _ => 29,
        },
        SchoolPeriod.ClubActivity when player.Club >= 0 && player.Club < details.Clubs.Count &&
            details.Clubs[player.Club].Category is >= 0 and < 8 => ClubRooms[details.Clubs[player.Club].Category],
        _ => null,
    };
}
