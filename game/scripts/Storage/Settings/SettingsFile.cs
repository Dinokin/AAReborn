using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Settings;

internal static class SettingsFile
{
    private const string StartupDisplayPath = "user://startup-display.cfg";

    private static string FilePath => Path.Combine(Assets.DataDirectory, "setting.ini");

    internal static OriginalSettingsFormat Read(IInstallationFiles files, EngineLog log)
    {
        try
        {
            using FileStream? source = OpenExisting(files, Path.Combine(files.DataDirectory, "setting.ini"));

            return new OriginalSettingsFormat(source);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            log.Warn($"Could not read setting.ini. {error.Message}");

            return new OriginalSettingsFormat(null);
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

            using (FileStream? source = OpenExisting(Assets.Files, path))
            {
                encoded = OriginalSettingsFormat.Encode(source, dirty, getValue, personalityIds);
            }

            using (var writer = new StreamWriter(Assets.Files.CreateNewFile(pending), encoded.Encoding))
            {
                writer.Write(encoded.Contents);
            }

            Assets.Files.MoveFile(pending, path, true);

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

    internal static void WriteStartupDisplay(Vector2I size, Window.ModeEnum mode)
    {
        string path = ProjectSettings.GlobalizePath(StartupDisplayPath);

        string contents = FormattableString.Invariant($"""
                                                       config_version=5
                                                       [display]
                                                       window/size/window_width_override={size.X}
                                                       window/size/window_height_override={size.Y}
                                                       window/size/mode={(int)mode}
                                                       """);

        try
        {
            if (File.Exists(path) && File.ReadAllText(path) == contents)
                return;

            string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

            try
            {
                File.WriteAllText(pending, contents);
                File.Move(pending, path, true);
            }
            finally
            {
                File.Delete(pending);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The game can still load the installation's settings at startup.
        }
    }

    private static FileStream? OpenExisting(IInstallationFiles files, string path) => files.FileExists(path) ? files.OpenRead(path) : null;
}