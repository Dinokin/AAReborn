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
        IInstallationFiles installation = Assets.Files;
        string directory = Path.Combine(installation.GetRebornDirectory(), "screenshots");
        string path = Path.Combine(directory, $"AAReborn_{timestamp}.png");
        if (installation is AndroidInstallationFiles android)
        {
            try
            {
                android.CreateDirectory(directory);
                android.WriteNewFile(path, screenshot.SavePngToBuffer());

                return new(Error.Ok, path);
            }
            catch (UnauthorizedAccessException)
            {
                return new(Error.FileNoPermission, path);
            }
            catch (IOException)
            {
                return new(Error.FileCantWrite, path);
            }
        }

        Error result = DirAccess.MakeDirRecursiveAbsolute(directory);
        if (result != Error.Ok)
            return new(result, path);

        return new(screenshot.SavePng(path), path);
    }
}
