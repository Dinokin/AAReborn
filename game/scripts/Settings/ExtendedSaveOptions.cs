using AAReborn.Gameplay.Campus;

namespace AAReborn.Settings;

internal static class ExtendedSaveOptions
{
    internal const string Group = "extsave";
    internal static readonly CampusPeriod[] AutosavePeriods =
        [.. Enum.GetValues<CampusPeriod>().Where(CampusSchedule.IsFreeTime), CampusPeriod.Home];

    internal static string AutosavePeriodSetting(CampusPeriod period)
    {
        return FormattableString.Invariant($"autosave_period_{(int)period}");
    }

    internal static bool ShouldAutosave(CampusPeriod period)
    {
        return GameSettings.Instance.GetValue(Group, AutosavePeriodSetting(period)).AsBool();
    }
}
