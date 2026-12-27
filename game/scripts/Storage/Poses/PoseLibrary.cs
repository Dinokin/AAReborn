using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Storage.Poses;

internal static class PoseLibrary
{
    private const int PreviewWidth = 160;
    private const int PreviewHeight = 90;

    private static string Thumbnail(string path) => $"user://pose-{path.Sha256Text()}.png";

    internal static void SavePreview(string path, Image image)
    {
        image.Resize(PreviewWidth, PreviewHeight);
        image.SavePng(Thumbnail(path));
    }

    internal static Image? LoadPreview(string path)
    {
        string thumbnail = Thumbnail(path);

        return FileAccess.FileExists(thumbnail) ? Image.LoadFromFile(thumbnail) : null;
    }

    internal static bool Delete(string path)
    {
        if (DirAccess.RemoveAbsolute(path) != Error.Ok)
            return false;

        string thumbnail = Thumbnail(path);

        if (FileAccess.FileExists(thumbnail))
            DirAccess.RemoveAbsolute(thumbnail);

        return true;
    }

    internal static void List(string folder, List<string> files)
    {
        if (!Directory.Exists(folder))
            return;

        foreach (string file in Directory.EnumerateFiles(folder))
        {
            if (file.EndsWith(PoseFiles.Extension, StringComparison.OrdinalIgnoreCase) || file.EndsWith(".scene", StringComparison.OrdinalIgnoreCase) || (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && PoseFiles.HasEmbeddedPose(file)))
                files.Add(file);
        }
    }
}