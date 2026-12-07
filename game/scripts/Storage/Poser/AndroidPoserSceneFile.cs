using AAReborn.Poser;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Poser;

internal static class AndroidPoserSceneFile
{
    internal const string Directory = "AAReborn/scenes";

    internal static string SavePath(string name)
    {
        name = name.Trim();
        string stem = name.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase) ? name[..^PoserSceneStore.Extension.Length] : name;
        if (stem.Length == 0 || stem.StartsWith('.') || stem.EndsWith('.') || stem.EndsWith(' ') || stem.AsSpan().ContainsAny("<>:\"/\\|?*") || stem.Any(char.IsControl) || CreatorCardFile.IsReservedFolderName(stem))
            throw new InvalidDataException("Enter a filename that can be shared between devices.");

        return Path.Combine(Directory, stem.Length == name.Length ? name + PoserSceneStore.Extension : name);
    }

    internal static bool IsInstallationPath(string path)
    {
        return !Path.IsPathRooted(path) && !path.StartsWith("user://", StringComparison.Ordinal) && !PoserItem.IsDocumentSource(path);
    }

    internal static LoadedPoserScene Read(PoserAssetSource source)
    {
        using var stream = source.OpenRead();
        string localDirectory = ProjectSettings.GlobalizePath("user://");
        if (stream.CanSeek)
            return PoserSceneStore.ReadPackage(stream, localDirectory);

        string temporary = Path.Combine(OS.GetCacheDir(), $"{Guid.NewGuid():N}.tmp");
        using var copy = new FileStream(temporary, FileMode.CreateNew, System.IO.FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        stream.CopyTo(copy);
        copy.Position = 0;
        return PoserSceneStore.ReadPackage(copy, localDirectory);
    }

    internal static void Save(IInstallationFiles files, string destination, PoserScene scene, bool overwrite)
    {
        string directory = Path.GetDirectoryName(destination)!;
        files.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".aareborn-{Guid.NewGuid():N}.tmp");
        var output = files.CreateNewFile(temporary);
        try
        {
            using (output)
                PoserSceneStore.WritePackage(output, scene);
            files.MoveFile(temporary, destination, overwrite);
        }
        finally
        {
            files.TryDeleteFile(temporary);
        }
    }
}
