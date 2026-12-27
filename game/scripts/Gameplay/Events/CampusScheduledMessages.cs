using AAReborn.Characters;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Events;

internal sealed record CampusHomeroomNotices(int InjurySeatA = -1, int InjurySeatB = -1, int DismissedTeacherPersonality = -1, int NewcomerSeat = -1, string DismissedTeacherName = "");
internal sealed record CampusHomeroomSelection(int Row, int? AdditionalRow, CampusHomeroomNotices RemainingNotices, string ReplacementName);

internal static class CampusScheduledMessages
{
    private const int OrdinaryMessageRows = 73;

    internal static bool AnnouncesTeacherDismissal(CampusHomeroomSelection selection) => selection.Row == (int)HomeroomMessageRow.DismissedTeacher || selection.AdditionalRow == (int)HomeroomMessageRow.DismissedTeacher;

    internal static CampusHomeroomSelection SelectPlayerEnding(CampusSocialState social, ClassData details, CampusEndingKind kind, int? subject)
    {
        // 448930 also shuffles the newcomer vector before the plain player-ending message.
        social.SelectNewcomer(CampusRandom.Draw);

        HomeroomMessageRow row = kind switch
        {
            CampusEndingKind.TeacherWitness => HomeroomMessageRow.PlayerTeacherDismissal,
            CampusEndingKind.TeacherAbsence => HomeroomMessageRow.PlayerTeacherAbsence,
            CampusEndingKind.PregnancyExpulsion => HomeroomMessageRow.PregnancyExpulsion,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        var name = "";

        if (subject is { } seat)
        {
            RosterMember member = details.Roster[seat];
            name = $"{member.Family} {member.Given}".Trim();
        }

        return new CampusHomeroomSelection((int)row, null, new CampusHomeroomNotices(), name);
    }

    internal static CampusHomeroomSelection SelectHomeroom(DayOfWeek weekday, int cycleDay, Func<int> draw, CampusHomeroomNotices? notices = null)
    {
        // 45D750 case 2 consumes higher-priority flags before 45DDD0 assembles any appendix.
        CampusHomeroomNotices remaining = notices ?? new CampusHomeroomNotices();
        bool assessment = CampusSchedule.IsExamDay(weekday, cycleDay);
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
            selectedMessageRow = cycleDay / CampusSchedule.ExamIntervalDays + (int)HomeroomMessageRow.Newcomer;
        }
        else if (remaining.NewcomerSeat != -1)
        {
            selectedMessageRow = NewcomerRow(remaining.NewcomerSeat);
        }
        else
        {
            selectedMessageRow = draw() % OrdinaryMessageRows;
        }

        int? additionalRow = null;

        if (assessment)
        {
            if (remaining.NewcomerSeat != -1)
            {
                additionalRow = NewcomerRow(remaining.NewcomerSeat);
            }
            else if (remaining.DismissedTeacherPersonality != -1)
            {
                additionalRow = (int)HomeroomMessageRow.DismissedTeacher;

                remaining = remaining with
                {
                    DismissedTeacherPersonality = -1
                };
            }
        }

        return new CampusHomeroomSelection(selectedMessageRow, additionalRow, remaining, notices?.DismissedTeacherName ?? "");
    }

    private static bool HasInjury(CampusHomeroomNotices notices) => notices.InjurySeatA != -1 || notices.InjurySeatB != -1;

    private static int InjuryRow(CampusHomeroomNotices notices) => notices.InjurySeatA == -1 ? (int)HomeroomMessageRow.OnlySecondInjured : notices.InjurySeatB == -1 ? (int)HomeroomMessageRow.OnlyFirstInjured : (int)HomeroomMessageRow.BothInjured;

    private static int NewcomerRow(int newcomerSeat) => newcomerSeat == ClassData.TeacherSeat ? (int)HomeroomMessageRow.NewTeacher : (int)HomeroomMessageRow.Newcomer;

    private enum HomeroomMessageRow
    {
        Newcomer = 73,
        FirstAssessment = 74,
        SecondAssessment = 75,
        ThirdAssessment = 76,
        BothInjured = 77,
        OnlySecondInjured = 78,
        OnlyFirstInjured = 79,
        PlayerTeacherDismissal = 80,
        DismissedTeacher = 81,
        PregnancyExpulsion = 215,
        PlayerTeacherAbsence = 218,
        NewTeacher = 219
    }
}