using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    internal int SelectTeacherDismissalTableSeat(ClassData details)
    {
        int selected = Social.SelectNewcomer(CampusSocialState.Draw);

        return details.Roster.ContainsKey(selected) ? selected : TeacherSeat;
    }

    internal int PrepareCampusPeriod(ClassData details, CampusPeriod period, CampusAutonomy? autonomy, bool retainAutomaticDate)
    {
        // 448000 advances the clock before calling settlement at 55EF10.
        Modules?.ChangeTimingPeriod(details, period);
        int[] loadedSeats = details.Roster.Keys.ToArray();
        Social.SettlePeriod(period, details.Weekday, loadedSeats);
        int newcomer = period is CampusPeriod.BeforeClass or CampusPeriod.Home ? -1 : Social.SelectNewcomer(CampusSocialState.Draw);
        autonomy?.Reset(retainAutomaticDate);

        return newcomer;
    }
}
