using Godot;

namespace AAReborn.Storage.Poser;

internal sealed class ExtractedSceneAssets(DirectoryInfo directory) : IDisposable
{
    internal static readonly string CacheRoot = Path.GetFullPath(Path.Combine(OS.GetCacheDir(), "AAReborn", "poser-scenes"));
    private static readonly string CachePrefix = CacheRoot + Path.DirectorySeparatorChar;

    public void Dispose()
    {
        directory.Delete(true);
    }

    internal static void CheckEmbeddedSibling(string source, string relative)
    {
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        if (!source.StartsWith(CachePrefix, comparison))
            return;

        // The cache layout is <session>/assets/<group>. Each model can only resolve files in its own group.
        int end = CacheRoot.Length;

        for (var component = 0; component < 3; component++)
        {
            end = source.IndexOf(Path.DirectorySeparatorChar, end + 1);

            if (end < 0)
                throw new InvalidDataException("Invalid cached Poser asset.");
        }

        string resolved = Path.GetFullPath(relative, Path.GetDirectoryName(source)!);

        if (!resolved.AsSpan().StartsWith(source.AsSpan(0, end + 1), comparison))
            throw new InvalidDataException($"Scene dependency '{relative}' is outside the embedded model.");
    }
}