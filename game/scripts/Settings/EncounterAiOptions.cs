namespace AAReborn.Settings;

internal static class EncounterAiOptions
{
    internal const string Group = "encounter_ai";
    internal const string MasterKey = "h_ai";
    internal const string EvilLoversKey = "evil_lovers_h_ai";

    internal static bool MasterEnabled => GameSettings.Instance.GetValue(Group, MasterKey).AsBool();
    internal static bool EvilLoversEnabled => GameSettings.Instance.GetValue(Group, EvilLoversKey).AsBool();
}