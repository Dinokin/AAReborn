using Godot;

namespace AAReborn.Storage.Settings;

internal static class StartupDisplayFile
{
    private const string StartupDisplayPath = "user://startup-display.cfg";

    internal static void Write(Vector2I size, Window.ModeEnum mode)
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
}