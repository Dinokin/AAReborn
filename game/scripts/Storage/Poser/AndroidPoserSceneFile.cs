using AAReborn.Poser;
using AAReborn.Storage.Installation;
using Godot;
using FileAccess = System.IO.FileAccess;

namespace AAReborn.Storage.Poser;

internal static class AndroidPoserSceneFile
{
    internal const string Directory = "AAReborn/scenes";

    internal static string SavePath(string name, string extension = PoserSceneStore.Extension)
    {
        name = name.Trim();
        string stem = name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? name[..^extension.Length] : name;

        if (stem.Length == 0 || stem.StartsWith('.') || stem.EndsWith('.') || stem.EndsWith(' ') || stem.AsSpan().ContainsAny("<>:\"/\\|?*") || stem.Any(char.IsControl))
            throw new InvalidDataException("Enter a filename that can be shared between devices.");

        return Path.Combine(Directory, stem.Length == name.Length ? name + extension : name);
    }

    internal static bool IsInstallationPath(string path) => !Path.IsPathRooted(path) && !path.StartsWith("user://", StringComparison.Ordinal) && !PoserAssetSource.IsDocumentSource(path);

    internal static Stream OpenRead(PoserAssetSource source)
    {
        Stream stream = source.OpenRead();

        if (stream.CanSeek)
            return stream;

        using (stream)
        {
            string temporary = Path.Combine(OS.GetCacheDir(), $"{Guid.NewGuid():N}.tmp");
            var copy = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);

            try
            {
                stream.CopyTo(copy);
                copy.Position = 0;

                return copy;
            }
            catch
            {
                copy.Dispose();

                throw;
            }
        }
    }

    internal static void Save(IInstallationFiles files, string destination, PoserScene scene, bool overwrite)
    {
        string directory = Path.GetDirectoryName(destination)!;
        files.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".aareborn-{Guid.NewGuid():N}.tmp");
        FileStream output = files.CreateNewFile(temporary);

        try
        {
            using (output)
            {
                PoserSceneStore.WritePackage(output, scene);
            }

            files.MoveFile(temporary, destination, overwrite);
        }
        finally
        {
            files.TryDeleteFile(temporary);
        }
    }

    internal static IEnumerable<string> List(AndroidInstallationFiles files, bool saving)
    {
        foreach (string path in files.FilesIn(Directory).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (path.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase) || (!saving && path.EndsWith(".scene", StringComparison.OrdinalIgnoreCase)))
                yield return Path.GetFileName(path);
        }
    }
}