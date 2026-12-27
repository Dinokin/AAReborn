using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U.Cards;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Cards;

internal static class CharacterAssetFiles
{
    internal static readonly object PublicationLock = new();

    internal static string OverrideRoot => Path.Combine(Assets.Files.DataDirectory, "override");

    internal static string OverrideFolder(string target)
    {
        IInstallationFiles files = Assets.Files;
        string root = OverrideRoot;

        try
        {
            if (!files.DirectoryExists(root))
                files.CreateDirectory(root);

            if (target.Length > 0)
            {
                string parent = Path.GetDirectoryName(AssetPath(files.DataDirectory, "override/" + target))!;

                if (files.DirectoryExists(parent))
                    return parent;
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return root;
        }

        return root;
    }

    internal static IEnumerable<InstallationEntry> ListOverrides(string folder)
    {
        IInstallationFiles files = Assets.Files;

        return files.List(folder).Where(Visible).OrderByDescending(static entry => entry.IsDirectory).ThenBy(static entry => entry.Path, StringComparer.OrdinalIgnoreCase);

        bool Visible(InstallationEntry entry) => !entry.IsHidden && !files.IsLink(entry.Path);
    }

    internal static byte[]? ReadAsset(string directory, string relative)
    {
        string path = AssetPath(directory, relative);

        return Assets.Files.FileExists(path) ? Assets.Files.ReadAllBytes(path) : null;
    }

    internal static string AssetPath(string directory, string relative) => ResolveNormalizedPath(directory, AauCardMetadata.NormalizeAssetPath(relative), null);

    internal static string ResolveNormalizedPath(string directory, ReadOnlySpan<char> normalized, Dictionary<string, Dictionary<string, string>>? folders)
    {
        string resolvedPath = directory;

        foreach (Range segment in normalized.Split('/'))
        {
            if (Assets.Files.IsLink(resolvedPath))
                throw new InvalidDataException("Character assets cannot use linked folders.");

            ReadOnlySpan<char> part = normalized[segment];

            if (folders is not null)
            {
                if (!folders.TryGetValue(resolvedPath, out Dictionary<string, string>? children))
                {
                    children = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                    foreach (InstallationEntry entry in Assets.Files.List(resolvedPath))
                        children.TryAdd(Path.GetFileName(entry.Path), entry.Path);

                    folders.Add(resolvedPath, children);
                }

                ref string? child = ref CollectionsMarshal.GetValueRefOrAddDefault(children.GetAlternateLookup<ReadOnlySpan<char>>(), part, out _);
                resolvedPath = child ??= Path.Join(resolvedPath, part);

                continue;
            }

            string nextPath = Path.Join(resolvedPath, part);

            if (!OperatingSystem.IsWindows())
                foreach (InstallationEntry entry in Assets.Files.List(resolvedPath))
                {
                    if (!Path.GetFileName(entry.Path.AsSpan()).Equals(part, StringComparison.OrdinalIgnoreCase))
                        continue;

                    nextPath = entry.Path;

                    break;
                }

            resolvedPath = nextPath;
        }

        if (Assets.Files.IsLink(resolvedPath))
            throw new InvalidDataException("Character assets cannot use linked files.");

        return resolvedPath;
    }
}