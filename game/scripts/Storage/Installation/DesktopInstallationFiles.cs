namespace AAReborn.Storage.Installation;

internal sealed class DesktopInstallationFiles(string dataDirectory) : IInstallationFiles
{
    public string DataDirectory { get; } = Path.GetFullPath(dataDirectory);
    public string Identity { get; } = Directory.GetParent(Path.GetFullPath(dataDirectory))?.FullName ?? Path.GetFullPath(dataDirectory);

    public IReadOnlyList<InstallationEntry> List(string directory)
    {
        if (!Directory.Exists(directory))
            return [];

        return new DirectoryInfo(directory).EnumerateFileSystemInfos().Select(ToEntry).ToArray();

        static InstallationEntry ToEntry(FileSystemInfo entry)
        {
            return new(entry.FullName, entry is DirectoryInfo, (entry.Attributes & FileAttributes.Hidden) != 0);
        }
    }

    public bool FileExists(string path)
    {
        return File.Exists(path);
    }

    public bool DirectoryExists(string path)
    {
        return Directory.Exists(path);
    }

    public bool IsLink(string path)
    {
        var entry = Directory.Exists(path) ? (FileSystemInfo)new DirectoryInfo(path) : new FileInfo(path);

        return entry.LinkTarget is not null || (entry.Exists && (entry.Attributes & FileAttributes.ReparsePoint) != 0);
    }

    public DateTime ModifiedUtc(string path)
    {
        return File.GetLastWriteTimeUtc(path);
    }

    public FileStream OpenRead(string path)
    {
        return File.OpenRead(path);
    }

    public FileStream OpenArchiveRead(string path)
    {
        return new(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    public ArchiveFileVersion? ArchiveVersion(string path)
    {
        var archive = new FileInfo(path);

        return archive.Exists ? new(archive.LastWriteTimeUtc, archive.Length, archive.CreationTimeUtc) : null;
    }

    public FileStream CreateNewFile(string path)
    {
        return new FileStream(path, FileMode.CreateNew, System.IO.FileAccess.Write);
    }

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
