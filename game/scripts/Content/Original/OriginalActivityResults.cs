using AAReborn.Formats.Original;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Content.Original;

internal static class OriginalActivityResults
{
    private enum BaseRow
    {
        Chat = 118,
        Study = 122,
        MassageGiver = 134,
        MassageReceiver = 138,
        Lunch = 142,
        PairOuting = 150,
        Special = 162,
        GroupOuting = 182,
    }

    private const int RowsPerAction = 4;
    private const int ScheduledResultEffectStart = 8;
    private const int FirstSpecialAction = (int)CampusAction.GroupStudyTogether;
    private const int LastSpecialAction = (int)CampusAction.GroupTakeRest;

    internal static int? ActivityRow(int actionId, bool playerInitiated, int tier)
    {
        // Native result table starts at the per-action row in 59E550.
        int? row = actionId switch
        {
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatLewdTopics => (int)BaseRow.Chat,
            >= (int)CampusAction.StudyTogether and <= (int)CampusAction.DoClubActivity => (int)BaseRow.Study + (actionId - (int)CampusAction.StudyTogether) * RowsPerAction,
            (int)CampusAction.StudyAtHome => (int)BaseRow.Study,
            (int)CampusAction.Massage => (int)(playerInitiated ? BaseRow.MassageGiver : BaseRow.MassageReceiver),
            (int)CampusAction.RequestMassage => (int)(playerInitiated ? BaseRow.MassageReceiver : BaseRow.MassageGiver),
            (int)CampusAction.HaveLunch or (int)CampusAction.TakeRest => (int)BaseRow.Lunch + (actionId - (int)CampusAction.HaveLunch) * RowsPerAction,
            >= FirstSpecialAction and <= LastSpecialAction => (int)BaseRow.Special + (actionId - FirstSpecialAction) * RowsPerAction,
            _ => null,
        };

        return row + tier;
    }

    internal static int OutingRow(int actionId, CampusOutingResult result)
    {
        int firstRow = result.Group
            ? (int)BaseRow.GroupOuting + (actionId - (int)CampusAction.GroupHaveFun) * RowsPerAction
            : (int)BaseRow.PairOuting + (actionId - (int)CampusAction.HaveFun) * RowsPerAction;

        return firstRow + result.Tier;
    }

    internal static string? ReadCaption(int row, Func<string, string, byte[]?> readMember)
    {
        var table = readMember("jg2p00_00_00", "jg2_00_00_03.lst");
        if (OriginalTableFormat.ReadLines(table).ElementAtOrDefault(Math.Max(0, row)) is not { } line)
            return null;

        int separator = line.IndexOf('\t');

        return separator < 0 ? line : line[..separator];
    }

    internal static int ResultEffect(int outcome)
    {
        return outcome + ScheduledResultEffectStart;
    }
}
