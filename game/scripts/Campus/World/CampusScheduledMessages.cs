using System.Text;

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
    private const int ShiftJisCodePage = 932;
    private const int MaximumMessageLines = 3;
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

    internal static string[] Read(byte[] table, int row)
    {
        if (row < 0)
        {
            return [];
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
        string text = encoding.GetString(table);
        using var reader = new StringReader(text);
        for (int index = 0; index < row; index++)
        {
            if (reader.ReadLine() is null)
            {
                return [];
            }
        }

        if (reader.ReadLine() is not { } line)
        {
            return [];
        }

        return line.Split('\t')
            .Take(MaximumMessageLines)
            .TakeWhile(
                column => column is not ("-1" or "" or "0"))
            .ToArray();
    }

    internal static string[] Read(byte[] table, CampusHomeroomSelection selection)
    {
        var lines = Read(table, selection.Row).ToList();
        foreach (int row in selection.AdditionalRows)
        {
            global::System.Collections.Generic.List<string> receiverLines = lines;
            global::System.Collections.Generic.IEnumerable<string> computedCollection = Read(table, row).Take(1);
            receiverLines.AddRange(computedCollection);
        }
        // Native 454650 substitutes only the first @ found across the message lines.
        for (int index = 0; index < lines.Count; index++)
        {
            int marker = lines[index].IndexOf('@');
            if (marker < 0)
            {
                continue;
            }

            lines[index] = lines[index][..marker] + selection.ReplacementName + lines[index][(marker + 1)..];
            break;
        }

        return lines.Take(MaximumMessageLines).ToArray();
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
        int row;
        if (HasInjury(remaining))
        {
            row = InjuryRow(remaining);
            remaining = remaining with
            {
                InjurySeatA = -1,
                InjurySeatB = -1
            };
        }
        else if (remaining.DismissedTeacherPersonality != -1)
        {
            row = (int)HomeroomMessageRow.DismissedTeacher;
            remaining = remaining with
            {
                DismissedTeacherPersonality = -1
            };
        }
        else if (assessment)
        {
            row = cycleDay / AssessmentIntervalDays + (int)HomeroomMessageRow.Newcomer;
        }
        else if (remaining.NewcomerSeat != -1)
        {
            row = NewcomerRow(remaining.NewcomerSeat);
        }
        else
        {
            row = draw() % OrdinaryMessageRows;
        }

        var additionalRows = new List<int>();
        if (assessment)
        {
            if (remaining.NewcomerSeat != -1)
            {
                global::System.Collections.Generic.List<int> receiverAdditionalRows = additionalRows;
                int computedItem = NewcomerRow(remaining.NewcomerSeat);
                receiverAdditionalRows.Add(computedItem);
            }
            else if (HasInjury(remaining))
            {
                global::System.Collections.Generic.List<int> receiverAdditionalRows2 = additionalRows;
                int computedItem2 = InjuryRow(remaining);
                receiverAdditionalRows2.Add(computedItem2);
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

        int computedRow = row;
        int[] computedAdditionalRows = additionalRows.ToArray();
        global::CampusHomeroomNotices computedRemainingNotices = remaining;
        string computedReplacementName = notices?.DismissedTeacherName ?? "";

        return new(
            computedRow,
            computedAdditionalRows,
            computedRemainingNotices,
            computedReplacementName);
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

    private static int NewcomerRow(int seat)
    {
        return seat == HomeroomTeacherSeat ? (int)HomeroomMessageRow.NewTeacher : (int)HomeroomMessageRow.Newcomer;
    }
}
