using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;

namespace AAReborn.Storage.Saves;

public sealed record ClassSave(
    string Id,
    long SavedAt,
    long PlaytimeMs,
    ClassData SavedClass)
{
    internal ClassSaveResume? Resume
    {
        get; init;
    }
}

internal sealed record ClassSaveResume(CampusPeriod? Period, bool ScheduledResultShown = false);

public sealed record ClassCatalog(IReadOnlyList<ClassSave> Records, int Unreadable);
