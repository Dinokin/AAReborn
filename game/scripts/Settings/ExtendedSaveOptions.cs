using AAReborn.Gameplay.Campus;

namespace AAReborn.Settings;

internal static class ExtendedSaveOptions
{
    internal const string Group = "extsave";

    internal static readonly CampusPeriod[] AutosavePeriods =
    [
        CampusPeriod.Lunch,
        CampusPeriod.BeforeClubs,
        CampusPeriod.Evening,
        CampusPeriod.Home
    ];

    internal static string AutosavePeriodSetting(CampusPeriod period) => FormattableString.Invariant($"autosave_period_{(int)period}");

    internal static bool ShouldAutosave(CampusPeriod period) => GameSettings.Instance.GetValue(Group, AutosavePeriodSetting(period)).AsBool();
}