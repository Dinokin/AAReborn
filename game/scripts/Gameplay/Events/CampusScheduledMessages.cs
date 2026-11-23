namespace AAReborn.Gameplay.Events;

internal sealed record CampusHomeroomNotices(
    int InjurySeatA = -1,
    int InjurySeatB = -1,
    int DismissedTeacherPersonality = -1,
    int NewcomerSeat = -1,
    string DismissedTeacherName = "");

internal sealed record CampusHomeroomSelection(
    int Row,
    int[] AdditionalRows,
    CampusHomeroomNotices RemainingNotices,
    string ReplacementName);

internal static class CampusScheduledMessages
{
    private const int AssessmentIntervalDays = 14;
    private const int OrdinaryMessageRows = 73;
    private const int HomeroomTeacherSeat = 24;

    private enum HomeroomMessageRow
    {
        Newcomer = 73,
        FirstAssessment = 74,
        SecondAssessment = 75,
        ThirdAssessment = 76,
        BothInjured = 77,
        OnlySecondInjured = 78,
        OnlyFirstInjured = 79,
        DismissedTeacher = 81,
        NewTeacher = 219
    }

    internal static CampusHomeroomSelection SelectHomeroom(
        DayOfWeek weekday,
        int cycleDay,
        Func<int> draw,
        CampusHomeroomNotices? notices = null)
    {
        // 45D750 case 2 consumes higher-priority flags before 45DDD0 assembles any appendix.
        var remaining = notices ?? new();
        bool assessment = weekday == DayOfWeek.Saturday && cycleDay % AssessmentIntervalDays == 0;
        int selectedMessageRow;
        if (HasInjury(remaining))
        {
            selectedMessageRow = InjuryRow(remaining);
            remaining = remaining with
            {
                InjurySeatA = -1,
                InjurySeatB = -1
            };
        }
        else if (remaining.DismissedTeacherPersonality != -1)
        {
            selectedMessageRow = (int)HomeroomMessageRow.DismissedTeacher;
            remaining = remaining with
            {
                DismissedTeacherPersonality = -1
            };
        }
        else if (assessment)
        {
            selectedMessageRow = cycleDay / AssessmentIntervalDays + (int)HomeroomMessageRow.Newcomer;
        }
        else if (remaining.NewcomerSeat != -1)
        {
            selectedMessageRow = NewcomerRow(remaining.NewcomerSeat);
        }
        else
        {
            selectedMessageRow = draw() % OrdinaryMessageRows;
        }

        var additionalRows = new List<int>();
        if (assessment)
        {
            if (remaining.NewcomerSeat != -1)
            {
                additionalRows.Add(NewcomerRow(remaining.NewcomerSeat));
            }
            else if (HasInjury(remaining))
            {
                additionalRows.Add(InjuryRow(remaining));
                remaining = remaining with
                {
                    InjurySeatA = -1,
                    InjurySeatB = -1
                };
            }
            else if (remaining.DismissedTeacherPersonality != -1)
            {
                additionalRows.Add((int)HomeroomMessageRow.DismissedTeacher);
                remaining = remaining with
                {
                    DismissedTeacherPersonality = -1
                };
            }
        }

        return new(selectedMessageRow, additionalRows.ToArray(), remaining, notices?.DismissedTeacherName ?? "");
    }

    private static bool HasInjury(CampusHomeroomNotices notices)
    {
        return notices.InjurySeatA != -1 || notices.InjurySeatB != -1;
    }

    private static int InjuryRow(CampusHomeroomNotices notices)
    {
        return notices.InjurySeatA == -1 ? (int)HomeroomMessageRow.OnlySecondInjured
            : notices.InjurySeatB == -1 ? (int)HomeroomMessageRow.OnlyFirstInjured : (int)HomeroomMessageRow.BothInjured;
    }

    private static int NewcomerRow(int newcomerSeat)
    {
        return newcomerSeat == HomeroomTeacherSeat ? (int)HomeroomMessageRow.NewTeacher : (int)HomeroomMessageRow.Newcomer;
    }
}
