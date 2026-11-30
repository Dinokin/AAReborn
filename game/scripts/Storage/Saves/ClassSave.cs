using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;

namespace AAReborn.Storage.Saves;

public sealed record ClassSave(
    string Id,
    long SavedAt,
    long PlaytimeMs,
    ClassData SavedClass)
{
    internal ClassSaveTrailer? Trailer
    {
        get; init;
    }

    internal ClassSaveResume? Resume => Trailer?.Resume;
    internal AauModuleSave? ModuleState => Trailer?.ModuleState;
}

internal enum CampusSnapshotStatus
{
    Legacy,
    Complete,
    UnsupportedVersion,
    Invalid
}

internal sealed record ClassSaveResume(CampusPeriod? Period, bool ScheduledResultShown = false)
{
    internal CampusSnapshot? Snapshot { get; init; }
    internal CampusSnapshotStatus SnapshotStatus { get; init; }
}

internal sealed record ClassSaveTrailer(ClassSaveResume? Resume, AauModuleSave? ModuleState);
