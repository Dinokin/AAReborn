using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Poser;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Poser;

internal sealed class PoserSceneInput : IDisposable
{
    private readonly Stream _stream;

    internal PoserSceneInput(string path)
    {
        using var source = new PoserAssetSource(path.StartsWith("user://", StringComparison.Ordinal) ? ProjectSettings.GlobalizePath(path) : path);
        ImportedName = source.Virtual ? source.Name : null;
        _stream = source.Virtual ? AndroidPoserSceneFile.OpenRead(source) : source.OpenRead();

        try
        {
            bool embedded = !source.Name.EndsWith(".scene", StringComparison.OrdinalIgnoreCase);

            if (!embedded || !PoserSceneFormat.ReadStageHeader(_stream))
                Assignment = AauPhotoPose.ReadScene(_stream, embedded);
        }
        catch
        {
            _stream.Dispose();

            throw;
        }
    }

    internal string? ImportedName { get; }
    internal AauPhotoPose.Source? Assignment { get; }

    public void Dispose()
    {
        _stream.Dispose();
    }

    internal string? SaveDestination(string path)
    {
        if (ImportedName is null || Assets.Files is not AndroidInstallationFiles android)
            return path;

        string? destination = PoserItem.IsDocumentSource(path) ? android.RelativeDocumentPath(path) : path;

        return destination?.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase) == true ? destination : null;
    }

    internal LoadedPoserScene ReadStage() => PoserSceneStore.ReadStageBody(_stream);
}