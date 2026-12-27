namespace AAReborn.Storage.Installation;

internal static class InstallationFileExtensions
{
    internal static string GetRebornDirectory(this IInstallationFiles files) => Path.Combine(Path.GetDirectoryName(files.DataDirectory) ?? "", "AAReborn");

    internal static IEnumerable<string> FilesIn(this IInstallationFiles files, string directory)
    {
        return files.List(directory).Where(static entry => !entry.IsDirectory).Select(static entry => entry.Path);
    }

    internal static IEnumerable<string> DirectoriesIn(this IInstallationFiles files, string directory)
    {
        return files.List(directory).Where(static entry => entry.IsDirectory).Select(static entry => entry.Path);
    }

    internal static IEnumerable<string>? TryVisibleFilesIn(this IInstallationFiles files, string directory)
    {
        try
        {
            return files.List(directory).Where(IsVisible).Select(static entry => entry.Path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        static bool IsVisible(InstallationEntry entry) => !entry.IsDirectory && !entry.IsHidden;
    }

    internal static string? FindPathByName(this IEnumerable<string> paths, string filename)
    {
        string? match = null;

        foreach (string path in paths)
        {
            if (Path.GetFileName(path.AsSpan()).Equals(filename, StringComparison.OrdinalIgnoreCase) && (match is null || string.CompareOrdinal(path, match) < 0))
                match = path;
        }

        return match;
    }

    internal static byte[] ReadAllBytes(this IInstallationFiles files, string path)
    {
        using FileStream stream = files.OpenRead(path);

        long length = stream.Length;

        if (length > Array.MaxLength)
            throw new IOException("The file is too large to read into memory.");

        byte[] bytes = GC.AllocateUninitializedArray<byte>((int)length);
        stream.ReadExactly(bytes);

        return bytes;
    }

    internal static void WriteNewFile(this IInstallationFiles files, string path, ReadOnlySpan<byte> bytes)
    {
        using FileStream stream = files.CreateNewFile(path);
        stream.Write(bytes);
    }

    internal static void TryDeleteFile(this IInstallationFiles files, string path)
    {
        try
        {
            files.DeleteFile(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}