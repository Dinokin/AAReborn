using System.Globalization;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Screenshots;

internal static class ScreenshotFile
{
    internal static Error Save(Image screenshot)
    {
        string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture);
        string filename = $"AAReborn_{timestamp}.png";
        if (Assets.Files is AndroidInstallationFiles android)
        {
            try
            {
                string folder = Path.Combine(AndroidInstallationFiles.RebornDirectory, "screenshots");
                android.CreateDirectory(folder);
                android.WriteNewFile(Path.Combine(folder, filename), screenshot.SavePngToBuffer());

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
        }

        string directory = ProjectSettings.GlobalizePath("user://screenshots");
        Error result = DirAccess.MakeDirRecursiveAbsolute(directory);
        if (result != Error.Ok)
            return result;

        return screenshot.SavePng(Path.Combine(directory, filename));
    }
}
