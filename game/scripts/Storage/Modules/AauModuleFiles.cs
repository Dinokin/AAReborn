using AAReborn.Formats.AA2U;
using AAReborn.AssetLoading;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Modules;

internal static class AauModuleFiles
{
    private const int MaximumLooseModuleBytes = 16 * 1024 * 1024;

    internal static IReadOnlyList<string> InstalledPaths(string dataDirectory)
    {
        if (dataDirectory.Length == 0)
            return [];

        return Assets.Files.FilesIn(ModuleDirectory(dataDirectory)).ToArray();
    }

    internal static IReadOnlyList<AauModule> ReadInstalled(string dataDirectory)
    {
        var modules = new List<AauModule>();
        foreach (string path in InstalledPaths(dataDirectory))
        {
            try
            {
                modules.Add(Read(path));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                continue;
            }
        }

        return modules.OrderBy(module => module.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static AauModule Read(string path)
    {
        using var stream = Assets.Files.OpenRead(path);
        if (stream.Length is <= 0 or > MaximumLooseModuleBytes)
            throw new InvalidDataException("Invalid AA2Unlimited module file size.");

        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);

        return AauModuleReader.ReadLoose(bytes);
    }

    internal static AauModule? Find(string dataDirectory, string name)
    {
        if (dataDirectory.Length == 0 || name.Length == 0 || name.IndexOfAny(['/', '\\', ':', '\0']) >= 0 || name is "." or "..")
            return null;

        try
        {
            string exact = Path.Combine(ModuleDirectory(dataDirectory), name);
            string? path = Assets.Files.FileExists(exact) ? exact : InstalledPaths(dataDirectory).Where(MatchesName).Order(StringComparer.Ordinal).FirstOrDefault();

            return path is null ? null : Read(path);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }

        bool MatchesName(string path)
        {
            return string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string ModuleDirectory(string dataDirectory)
    {
        return Path.Combine(dataDirectory, "override", "module");
    }
}
