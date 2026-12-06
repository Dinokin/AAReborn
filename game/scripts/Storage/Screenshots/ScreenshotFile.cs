using System.Globalization;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Screenshots;

internal static class ScreenshotFile
{
    internal readonly record struct SavedImage(Error Status, string Path);

    internal static SavedImage Save(Image screenshot)
    {
        string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture);
        string filename = $"AAReborn_{timestamp}.png";
        if (Assets.Files is AndroidInstallationFiles android)
        {
            string folder = Path.Combine(AndroidInstallationFiles.RebornDirectory, "screenshots");
            string target = Path.Combine(folder, filename);
            try
            {
                android.CreateDirectory(folder);
                android.WriteNewFile(target, screenshot.SavePngToBuffer());

                return new(Error.Ok, target);
            }
            catch (UnauthorizedAccessException)
            {
                return new(Error.FileNoPermission, target);
            }
            catch (IOException)
            {
                return new(Error.FileCantWrite, target);
            }
        }

        string directory = ProjectSettings.GlobalizePath("user://screenshots");
        string path = Path.Combine(directory, filename);
        Error result = DirAccess.MakeDirRecursiveAbsolute(directory);
        if (result != Error.Ok)
            return new(result, path);

        return new(screenshot.SavePng(path), path);
    }
}
