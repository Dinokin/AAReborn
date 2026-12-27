using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Hardlinker;

internal static class HardlinkerPaths
{
    internal const string TextureFolder = "harderlinker";

    internal static string CreateDirectoryUnder(IInstallationFiles files, string root, string name)
    {
        string path = Path.Combine(root, name);
        CheckLink(files, path);
        files.CreateDirectory(path);

        return path;
    }

    internal static void CheckLink(IInstallationFiles files, string path)
    {
        if (files.IsLink(path))
            throw new IOException($"Cannot update linked path {Path.GetFileName(path)}.");
    }
}