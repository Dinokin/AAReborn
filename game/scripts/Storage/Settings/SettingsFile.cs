using Godot;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Settings;

internal static class SettingsFile
{
    private static string FilePath => Path.Combine(Assets.DataDirectory, "setting.ini");

    internal static OriginalSettingsFormat Read(IInstallationFiles files)
    {
        try
        {
            using var source = OpenExisting(files, Path.Combine(files.DataDirectory, "setting.ini"));

            return new(source);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Could not read setting.ini. {error.Message}");

            return new(null);
        }
    }

    internal static Error Write(HashSet<(string, string)> dirty, Func<string, string, Variant> getValue, IEnumerable<int> personalityIds)
    {
        string path = FilePath;
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (!Assets.Files.DirectoryExists(Assets.DataDirectory))
                return Error.FileBadPath;

            OriginalSettingsFormat.EncodedSettings encoded;
            using (var source = OpenExisting(Assets.Files, path))
                encoded = OriginalSettingsFormat.Encode(source, dirty, getValue, personalityIds);

            using (var writer = new StreamWriter(Assets.Files.CreateNewFile(pending), encoded.Encoding))
                writer.Write(encoded.Contents);
            Assets.Files.MoveFile(pending, path, overwrite: true);

            return Error.Ok;
        }
        catch (UnauthorizedAccessException)
        {
            return Error.FileNoPermission;
        }
        catch (IOException)
        {
            return Error.FileCantWrite;
        }
        finally
        {
            Assets.Files.TryDeleteFile(pending);
        }
    }

    private static FileStream? OpenExisting(IInstallationFiles files, string path)
    {
        return files.FileExists(path) ? files.OpenRead(path) : null;
    }
}
