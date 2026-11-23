using Godot;
using File = System.IO.File;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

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
            if (!Directory.Exists(Assets.DataDirectory))
                return Error.FileBadPath;

            OriginalSettingsFormat.EncodedSettings encoded;
            using (var source = OpenExisting(path))
                encoded = OriginalSettingsFormat.Encode(source, dirty, getValue, personalityIds);

            File.WriteAllText(pending, encoded.Contents, encoded.Encoding);
            File.Move(pending, path, true);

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
            if (File.Exists(pending))
                DirAccess.RemoveAbsolute(pending);
        }
    }

    private static FileStream? OpenExisting(string path)
    {
        return File.Exists(path) ? File.OpenRead(path) : null;
    }
}
