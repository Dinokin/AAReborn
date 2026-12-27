namespace AAReborn.Storage.Installation;

internal readonly record struct InstallationEntry(string Path, bool IsDirectory, bool IsHidden, bool IsLink = false);

internal interface IInstallationFiles
{
    string Identity { get; }
    string DataDirectory { get; }
    IReadOnlyList<InstallationEntry> List(string directory);
    bool FileExists(string path);
    bool DirectoryExists(string path);
    bool IsLink(string path);
    DateTime ModifiedUtc(string path);
    string? ResolveLoosePath(string root, ReadOnlySpan<string> parts);
    FileStream? OpenLoose(string path);
    FileStream OpenRead(string path);
    FileStream OpenArchiveRead(string path) => OpenRead(path);

    FileStream CreateNewFile(string path);
    FileStream OpenOrCreateFile(string path);
    void CreateDirectory(string path);
    void MoveFile(string source, string destination, bool overwrite = false);
    void DeleteFile(string path);
}