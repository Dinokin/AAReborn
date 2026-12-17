namespace AAReborn.Storage.Installation;

internal sealed class DesktopInstallationFiles(string dataDirectory) : IInstallationFiles
{
    public string DataDirectory { get; } = Path.GetFullPath(dataDirectory);
    public string Identity { get; } = Directory.GetParent(Path.GetFullPath(dataDirectory))?.FullName ?? Path.GetFullPath(dataDirectory);

    public IReadOnlyList<InstallationEntry> List(string directory)
    {
        if (!Directory.Exists(directory))
            return [];

        try
        {
            return new DirectoryInfo(directory).EnumerateFileSystemInfos().Select(ToEntry).ToArray();
        }
        catch (DirectoryNotFoundException)
        {
            // Directory.Exists can return true for a junction with a missing target.
            return [];
        }

        static InstallationEntry ToEntry(FileSystemInfo entry)
        {
            FileAttributes attributes = entry.Attributes;

            return new InstallationEntry(entry.FullName, entry is DirectoryInfo, (attributes & FileAttributes.Hidden) != 0, (attributes & FileAttributes.ReparsePoint) != 0);
        }
    }

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool IsLink(string path)
    {
        FileSystemInfo entry = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);

        return entry.LinkTarget is not null || (entry.Exists && (entry.Attributes & FileAttributes.ReparsePoint) != 0);
    }

    public DateTime ModifiedUtc(string path) => File.GetLastWriteTimeUtc(path);

    public FileStream OpenRead(string path) => File.OpenRead(path);

    public FileStream OpenArchiveRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    public FileStream CreateNewFile(string path) => new(path, FileMode.CreateNew, FileAccess.Write);

    public FileStream OpenOrCreateFile(string path) => new(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);

    public void CreateDirectory(string path)
    {
        Directory.CreateDirectory(path);
    }

    public void MoveFile(string source, string destination, bool overwrite = false)
    {
        File.Move(source, destination, overwrite);
    }

    public void DeleteFile(string path)
    {
        File.Delete(path);
    }
}