using System.Runtime.CompilerServices;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Modules;

internal static class AauModuleFiles
{
    private const int MaximumLooseModuleBytes = 16 * 1024 * 1024;
    private static readonly ConditionalWeakTable<byte[], AauModule> Installed = new();

    internal static IEnumerable<string> InstalledPaths(string dataDirectory)
    {
        if (dataDirectory.Length == 0)
            return [];

        return Assets.Files.FilesIn(ModuleDirectory(dataDirectory));
    }

    internal static IReadOnlyList<AauModule> ReadInstalled(string dataDirectory)
    {
        var modules = new List<AauModule>();

        foreach (string path in InstalledPaths(dataDirectory))
        {
            try
            {
                byte[]? bytes = Assets.Instance.ReadSharedFile(path, MaximumLooseModuleBytes);

                if (bytes is null)
                    modules.Add(Read(path));
                else if (bytes.Length != 0)
                    modules.Add(Installed.GetValue(bytes, Parse));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
            }
        }

        return modules.OrderBy(module => module.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static AauModule Parse(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);

        return AauModuleReader.ReadLoose(stream, bytes.Length);
    }

    internal static AauModule Read(string path)
    {
        using FileStream stream = Assets.Files.OpenRead(path);
        long length = stream.Length;

        if (length is <= 0 or > MaximumLooseModuleBytes)
            throw new InvalidDataException("Invalid AA2Unlimited module file size.");

        return AauModuleReader.ReadLoose(stream, length);
    }

    internal static AauModule? Find(string dataDirectory, string name)
    {
        if (dataDirectory.Length == 0 || name.Length == 0 || name.AsSpan().IndexOfAny("/\\:\0") >= 0 || name is "." or "..")
            return null;

        try
        {
            string exact = Path.Combine(ModuleDirectory(dataDirectory), name);
            string? path = Assets.Files.FileExists(exact) ? exact : InstalledPaths(dataDirectory).FindPathByName(name);

            return path is null ? null : Read(path);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string ModuleDirectory(string dataDirectory) => Path.Combine(dataDirectory, "override", "module");
}