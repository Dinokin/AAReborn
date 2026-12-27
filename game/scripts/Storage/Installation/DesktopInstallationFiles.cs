using System.Text.Json;

namespace AAReborn.Storage.Installation;

internal readonly record struct InstallationLocation(string? Directory, string Error);

internal sealed class DesktopInstallationFiles(string dataDirectory) : IInstallationFiles
{
    private const string ConfigFileName = "config.json";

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

    public string? ResolveLoosePath(string root, ReadOnlySpan<string> parts)
    {
        string combined = parts.Length switch
        {
            1 => Path.Combine(root, parts[0]),
            2 => Path.Combine(root, parts[0], parts[1]),
            _ => Path.Combine(root, Path.Combine(parts))
        };

        if (FileExists(combined) || DirectoryExists(combined))
            return combined;

        if (OperatingSystem.IsWindows())
            return null;

        string resolvedPath = root;

        foreach (string part in parts)
        {
            string? match = List(resolvedPath).Select(static entry => entry.Path).FindPathByName(part);

            if (match is null)
                return null;

            resolvedPath = match;
        }

        return resolvedPath;
    }

    public FileStream? OpenLoose(string path) => FileExists(path) ? OpenRead(path) : null;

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

    internal static InstallationLocation ResolveInstallation(string executableDirectory)
    {
        string configPath = Path.Combine(executableDirectory, ConfigFileName);

        try
        {
            using var config = JsonDocument.Parse(File.ReadAllText(configPath));
            string? dataPath = config.RootElement.ValueKind == JsonValueKind.Object && config.RootElement.TryGetProperty("dataPath", out JsonElement pathElement) && pathElement.ValueKind == JsonValueKind.String ? pathElement.GetString() : null;

            if (string.IsNullOrWhiteSpace(dataPath))
                return new InstallationLocation(null, $"Set the path to the original AA2 data folder in {ConfigFileName}. Expected a JSON property named dataPath.");

            return new InstallationLocation(Path.GetFullPath(dataPath, executableDirectory), "");
        }
        catch (FileNotFoundException)
        {
            string fallbackDirectory = Path.Combine(executableDirectory, "data");

            if (!Directory.Exists(fallbackDirectory))
                return new InstallationLocation(null, $"Neither {ConfigFileName} nor the AA2 data folder was found beside the executable.\nPlace the original game's data folder at {fallbackDirectory}, or create {configPath} with a dataPath string pointing to it.");

            return new InstallationLocation(fallbackDirectory, "");
        }
        catch (JsonException)
        {
            return new InstallationLocation(null, $"Could not read {configPath}. Make sure it contains valid JSON with a dataPath string.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new InstallationLocation(null, $"Could not read the AA2 data folder path from {configPath}: {exception.Message}");
        }
    }
}