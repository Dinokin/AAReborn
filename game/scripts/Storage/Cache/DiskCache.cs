using System.IO.Enumeration;
using Godot;

namespace AAReborn.Storage.Cache;

internal readonly record struct DiskCacheUsage(long CharacterBytes, long ThumbnailBytes);
internal readonly record struct DiskCacheCleanup(long FreedBytes, bool Complete);

internal static class DiskCache
{
    internal const int DefaultLimitMiB = 5120;
    private const long BytesPerMiB = 1024L * 1024;
    private const int RetainedPercent = 80;
    private const int Disabled = -1;
    private static readonly string Root = Path.Combine(OS.GetCacheDir(), "AAReborn");
    internal static readonly string CharacterDirectory = Path.Combine(Root, "characters");
    internal static readonly string ThumbnailDirectory = Path.Combine(Root, "creator");
    private static readonly DateTime SessionStart = DateTime.UtcNow;

    private static readonly EnumerationOptions CacheEntries = new()
    {
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false
    };

    private static readonly Lock State = new();
    private static readonly Lock Storage = new();
    private static Task<DiskCacheUsage>? _usage;
    private static Task<DiskCacheCleanup>? _cleanup;
    private static int _revision;
    private static volatile int _generation = Disabled;
    private static volatile int _limitMiB;
    private static long _storedBytes;

    internal static int Generation => _generation;

    internal static void Configure(int limitMiB)
    {
        lock (State)
        {
            if (_limitMiB == limitMiB)
                return;

            _limitMiB = limitMiB;

            if (_cleanup is not null)
                return;

            if (limitMiB == 0)
            {
                _generation = Disabled;

                return;
            }

            if (_generation == Disabled)
                _generation = ++_revision;

            _usage = Task.Run(Measure);
        }
    }

    internal static Task<DiskCacheUsage> GetUsageAsync()
    {
        lock (State)
        {
            if (_usage is { IsCompleted: false })
                return _usage;

            return _usage = Task.Run(Measure);
        }
    }

    internal static Task<DiskCacheCleanup> ClearAsync()
    {
        lock (State)
        {
            _generation = Disabled;
            _usage = null;

            return _cleanup ??= Task.Run(Clear);
        }
    }

    internal static void Touch(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A concurrent eviction must not invalidate an already loaded resource.
        }
    }

    internal static bool Publish(string temporary, string path, int generation)
    {
        lock (Storage)
        {
            if (generation < 0 || generation != Generation)
                return false;

            long limit = _limitMiB * BytesPerMiB;
            long size = new FileInfo(temporary).Length;

            if (size > limit)
                return false;

            var existing = new FileInfo(path);
            long replaced = existing.Exists ? existing.Length : 0;
            File.Move(temporary, path, true);
            _storedBytes += size - replaced;

            if (_storedBytes > limit)
                Trim(limit);

            return true;
        }
    }

    private static DiskCacheCleanup Clear()
    {
        try
        {
            lock (Storage)
            {
                return Scan(clear: true).Cleanup;
            }
        }
        finally
        {
            lock (State)
            {
                _cleanup = null;

                if (_limitMiB > 0)
                    _generation = ++_revision;
            }
        }
    }

    private static DiskCacheUsage Measure()
    {
        lock (Storage)
        {
            long limit = _limitMiB * BytesPerMiB;

            if (limit > 0 && _storedBytes > limit)
                return Trim(limit);

            DiskCacheUsage usage = Scan().Usage;

            return limit > 0 && _storedBytes > limit ? Trim(limit) : usage;
        }
    }

    private static DiskCacheUsage Trim(long limit)
    {
        var files = new List<CacheFile>();
        DiskCacheUsage usage = Scan(files).Usage;

        if (_storedBytes <= limit)
            return usage;

        long target = limit * RetainedPercent / 100;
        files.Sort(CompareRecency);

        foreach (CacheFile file in files)
        {
            if (_storedBytes <= target || Generation < 0)
                break;

            if (!Delete(file.Path))
                continue;

            _storedBytes -= file.Size;

            usage = file.Path.StartsWith(CharacterDirectory, StringComparison.Ordinal)
                ? usage with
                {
                    CharacterBytes = usage.CharacterBytes - file.Size
                }
                : usage with
                {
                    ThumbnailBytes = usage.ThumbnailBytes - file.Size
                };
        }

        return usage;
    }

    private static int CompareRecency(CacheFile left, CacheFile right) => left.LastUse.CompareTo(right.LastUse);

    private static bool Delete(string path)
    {
        try
        {
            File.Delete(path);

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static Inventory Scan(List<CacheFile>? candidates = null, bool clear = false)
    {
        var complete = true;
        long freed = 0;
        long characters = Visit(CharacterDirectory);
        long thumbnails = Visit(ThumbnailDirectory);
        _storedBytes = characters + thumbnails;

        return new Inventory(new DiskCacheUsage(characters, thumbnails), new DiskCacheCleanup(freed, complete));

        long Visit(string directory)
        {
            long bytes = 0;

            try
            {
                if ((new DirectoryInfo(directory).Attributes & FileAttributes.ReparsePoint) != 0)
                    return 0;

                foreach (long length in new FileSystemEnumerable<long>(directory, Inspect, CacheEntries))
                    bytes += length;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                complete = false;
            }

            return bytes;
        }

        long Inspect(ref FileSystemEntry entry)
        {
            if (entry.IsDirectory)
                return Visit(entry.ToFullPath());

            // Active writers own their temporary files until publication or cancellation.
            if (entry.FileName.EndsWith(".tmp", StringComparison.Ordinal) && entry.LastWriteTimeUtc >= SessionStart)
                return 0;

            long length = entry.Length;

            if (clear)
            {
                if (Delete(entry.ToFullPath()))
                {
                    freed += length;

                    return 0;
                }

                complete = false;
            }

            candidates?.Add(new CacheFile(entry.ToFullPath(), length, entry.LastWriteTimeUtc.UtcTicks));

            return length;
        }
    }

    private readonly record struct CacheFile(string Path, long Size, long LastUse);
    private readonly record struct Inventory(DiskCacheUsage Usage, DiskCacheCleanup Cleanup);
}