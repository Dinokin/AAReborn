using AAReborn.AssetLoading;
using AAReborn.Formats.Reborn;
using AAReborn.Poser;

namespace AAReborn.Storage.Poser;

internal static class PoserSceneStore
{
    internal const string Extension = ".aarposer";

    internal static void Save(string path, PoserScene scene)
    {
        string destination = ScenePath(path);
        string directory = Path.GetDirectoryName(destination)!;
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                PoserSceneFormat.Write(stream, scene, new(directory, Assets.DataDirectory));
                stream.Flush(true);
            }

            File.Move(temporary, destination, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static PoserScene Load(string path)
    {
        string scene = ScenePath(path);
        using var stream = File.OpenRead(scene);
        try
        {
            return PoserSceneFormat.Read(stream, new(Path.GetDirectoryName(scene)!, Assets.DataDirectory));
        }
        catch (Exception error) when (error is EndOfStreamException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("The Poser scene contains incomplete or invalid data.", error);
        }
    }

    private static string ScenePath(string path)
    {
        return path.StartsWith("user://", StringComparison.Ordinal) ? Godot.ProjectSettings.GlobalizePath(path) : Path.GetFullPath(path);
    }
}
