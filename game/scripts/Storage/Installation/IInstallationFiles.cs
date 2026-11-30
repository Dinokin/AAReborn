namespace AAReborn.Storage.Installation;

internal readonly record struct InstallationEntry(string Path, bool IsDirectory, bool IsHidden);
internal readonly record struct ArchiveFileVersion(DateTime ModifiedUtc, long? Length = null, DateTime? CreatedUtc = null, string? DocumentId = null);

internal interface IInstallationFiles
{
    string Identity { get; }
    string DataDirectory { get; }
    IReadOnlyList<InstallationEntry> List(string directory);
    bool FileExists(string path);
    bool DirectoryExists(string path);
    bool IsLink(string path);
    DateTime ModifiedUtc(string path);
    FileStream OpenRead(string path);
    FileStream OpenArchiveRead(string path)
    {
        return OpenRead(path);
    }

    ArchiveFileVersion? ArchiveVersion(string path)
    {
        if (!FileExists(path))
            return null;

        var modified = ModifiedUtc(path);

        return modified == DateTime.UnixEpoch ? null : new(modified);
    }

    FileStream CreateNewFile(string path);
    void CreateDirectory(string path);
    void MoveFile(string source, string destination, bool overwrite = false);
    void DeleteFile(string path);
}

internal static class InstallationFileExtensions
{
    internal static IEnumerable<string> FilesIn(this IInstallationFiles files, string directory)
    {
        return files.List(directory).Where(entry => !entry.IsDirectory).Select(entry => entry.Path);
    }

    internal static IEnumerable<string> DirectoriesIn(this IInstallationFiles files, string directory)
    {
        return files.List(directory).Where(entry => entry.IsDirectory).Select(entry => entry.Path);
    }

    internal static IEnumerable<string>? TryVisibleFilesIn(this IInstallationFiles files, string directory)
    {
        try
        {
            return files.List(directory).Where(entry => !entry.IsDirectory && !entry.IsHidden).Select(entry => entry.Path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string? FindPathByName(this IEnumerable<string> paths, string filename)
    {
        string? match = null;
        foreach (string path in paths)
        {
            if (Path.GetFileName(path).Equals(filename, StringComparison.OrdinalIgnoreCase) && (match is null || string.CompareOrdinal(path, match) < 0))
                match = path;
        }

        return match;
    }

    internal static byte[] ReadAllBytes(this IInstallationFiles files, string path)
    {
        using var stream = files.OpenRead(path);
        if (stream.Length > Array.MaxLength)
            throw new IOException("The file is too large to read into memory.");

        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);

        return bytes;
    }

    internal static void WriteNewFile(this IInstallationFiles files, string path, ReadOnlySpan<byte> bytes)
    {
        using var stream = files.CreateNewFile(path);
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
