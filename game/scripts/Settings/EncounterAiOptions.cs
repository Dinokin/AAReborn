namespace AAReborn.Settings;

internal static class EncounterAiOptions
{
    internal const string Group = "encounter_ai";
    internal const string MasterKey = "h_ai";
    internal const string EvilLoversKey = "evil_lovers_h_ai";

    internal static bool MasterEnabled
    {
        get => GameSettings.Instance.GetValue(Group, MasterKey).AsBool();
    }
}
