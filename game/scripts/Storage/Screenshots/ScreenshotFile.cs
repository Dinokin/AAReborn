using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Screenshots;

internal static class ScreenshotFile
{
    internal static Task<Error> SaveCapture(Image screenshot, IInstallationFiles installation)
    {
        return Task.Run(Encode);

        Error Encode()
        {
            using (screenshot)
            {
                return Save(screenshot, installation).Status;
            }
        }
    }

    internal static SavedImage Save(Image screenshot, IInstallationFiles? installation = null)
    {
        var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture);
        installation ??= Assets.Files;
        string directory = Path.Combine(installation.GetRebornDirectory(), "screenshots");
        string path = Path.Combine(directory, $"AAReborn_{timestamp}.png");

        if (installation is not AndroidInstallationFiles)
        {
            Error result = DirAccess.MakeDirRecursiveAbsolute(directory);

            return new SavedImage(result == Error.Ok ? screenshot.SavePng(path) : result, path);
        }

        try
        {
            byte[] png = screenshot.SavePngToBuffer();

            if (png.Length == 0)
                return new SavedImage(Error.FileCantWrite, path);

            installation.CreateDirectory(directory);
            installation.WriteNewFile(path, png);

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
    }

    internal readonly record struct SavedImage(Error Status, string Path);
}