using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Screenshots;

internal static class ScreenshotFile
{
    internal static SavedImage Save(Image screenshot)
    {
        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture);
        IInstallationFiles installation = Assets.Files;
        string directory = Path.Combine(installation.GetRebornDirectory(), "screenshots");
        string path = Path.Combine(directory, $"AAReborn_{timestamp}.png");

        if (installation is AndroidInstallationFiles android)
            try
            {
                android.CreateDirectory(directory);
                android.WriteNewFile(path, screenshot.SavePngToBuffer());

                return new SavedImage(Error.Ok, path);
            }
            catch (UnauthorizedAccessException)
            {
                return new SavedImage(Error.FileNoPermission, path);
            }
            catch (IOException)
            {
                return new SavedImage(Error.FileCantWrite, path);
            }

        Error result = DirAccess.MakeDirRecursiveAbsolute(directory);

        if (result != Error.Ok)
            return new SavedImage(result, path);

        return new SavedImage(screenshot.SavePng(path), path);
    }

    internal readonly record struct SavedImage(Error Status, string Path);
}