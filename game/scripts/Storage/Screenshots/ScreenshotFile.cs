using System.Globalization;
using Godot;

namespace AAReborn.Storage.Screenshots;

internal static class ScreenshotFile
{
    internal static Error Save(Image screenshot)
    {
        string directory = ProjectSettings.GlobalizePath("user://screenshots");
        Error result = DirAccess.MakeDirRecursiveAbsolute(directory);
        if (result != Error.Ok)
            return result;

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture);

        return screenshot.SavePng(Path.Combine(directory, $"AAReborn_{timestamp}.png"));
    }
}
