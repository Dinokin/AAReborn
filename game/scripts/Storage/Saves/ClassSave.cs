using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Class;

namespace AAReborn.Storage.Saves;

public sealed record ClassSave(string Id, long SavedAt, long PlaytimeMs, ClassData SavedClass)
{
    internal ClassSaveTrailer? Trailer { get; init; }

    internal ClassSaveResume? Resume => Trailer?.Resume;
    internal AauModuleSave? ModuleState => Trailer?.ModuleState;
}