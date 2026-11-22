using System.Text.Json.Nodes;

internal enum ClassSaveOwner
{
    Original = 0,
    AAReborn = 1
}

public sealed record ClassSave(
    string Id,
    long SavedAt,
    long PlaytimeMs,
    ClassData SavedClass)
{
    internal ClassSaveOwner Owner
    {
        get; init;
    }
    internal JsonObject? ModuleStorage
    {
        get; init;
    }
    internal ClassSaveResume? Resume
    {
        get; init;
    }
}

internal sealed record ClassSaveResume(CampusPeriod? Period, bool ScheduledResultShown = false);

public sealed record ClassCatalog(IReadOnlyList<ClassSave> Records, int Unreadable);
