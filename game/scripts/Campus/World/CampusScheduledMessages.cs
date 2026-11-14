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
    internal static string[] Read(byte[] table, int row)
    {
        if (row < 0)
        {
            return [];
        }

        using var reader = new StringReader(CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetString(table));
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
            .Take(3)
            .TakeWhile(
                column => column is not ("-1" or "" or "0"))
            .ToArray();
    }

    internal static string[] Read(byte[] table, CampusHomeroomSelection selection)
    {
        var lines = Read(table, selection.Row).ToList();
        foreach (int row in selection.AdditionalRows)
        {
            lines.AddRange(Read(table, row).Take(1));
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

        return lines.Take(3).ToArray();
    }

    internal static CampusHomeroomSelection SelectHomeroom(
        DayOfWeek weekday,
        int cycleDay,
        Func<int> draw,
        CampusHomeroomNotices? notices = null)
    {
        // 45D750 case 2 consumes higher-priority flags before 45DDD0 assembles any appendix.
        var remaining = notices ?? new();
        bool assessment = weekday == DayOfWeek.Saturday && cycleDay % 14 == 0;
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
            row = 81;
            remaining = remaining with
            {
                DismissedTeacherPersonality = -1
            };
        }
        else if (assessment)
        {
            row = cycleDay / 14 + 73;
        }
        else if (remaining.NewcomerSeat != -1)
        {
            row = NewcomerRow(remaining.NewcomerSeat);
        }
        else
        {
            row = draw() % 73;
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
                additionalRows.Add(81);
                remaining = remaining with
                {
                    DismissedTeacherPersonality = -1
                };
            }
        }

        return new(
            row,
            additionalRows.ToArray(),
            remaining,
            notices?.DismissedTeacherName ?? "");
    }

    private static bool HasInjury(CampusHomeroomNotices notices)
    {
        return notices.InjurySeatA != -1 || notices.InjurySeatB != -1;
    }

    private static int InjuryRow(CampusHomeroomNotices notices)
    {
        return notices.InjurySeatA == -1 ? 78 : notices.InjurySeatB == -1 ? 79 : 77;
    }

    private static int NewcomerRow(int seat)
    {
        return seat == 24 ? 219 : 73;
    }
}
