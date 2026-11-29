using Godot;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Settings;

internal static class SettingsFile
{
    private static string FilePath => Path.Combine(Assets.DataDirectory, "setting.ini");

    internal static Dictionary<(string, string), Variant> Read(IEnumerable<int> personalityIds)
    {
        try
        {
            using var source = OpenExisting(FilePath);

            return OriginalSettingsFormat.Read(source, personalityIds);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Could not read setting.ini. {error.Message}");

            return [];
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
            using (var source = OpenExisting(path))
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

    private static FileStream? OpenExisting(string path)
    {
        return Assets.Files.FileExists(path) ? Assets.Files.OpenRead(path) : null;
    }
}
