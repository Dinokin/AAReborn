using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Formats.Original.ClassSaves;

internal enum CampusSnapshotStatus
{
    Bedroom,
    Complete,
    UnsupportedVersion,
    Invalid
}

internal sealed record ClassSaveResume(CampusPeriod? Period)
{
    internal CampusSnapshot? Snapshot { get; init; }
    internal CampusSnapshotStatus SnapshotStatus { get; init; }
}

internal sealed record ClassSaveTrailer(ClassSaveResume Resume, AauModuleSave? ModuleState);