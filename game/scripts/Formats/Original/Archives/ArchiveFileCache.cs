using AAReborn.Storage.Installation;
using Microsoft.Win32.SafeHandles;

namespace AAReborn.Formats.Original.Archives;

internal sealed class ArchiveFileCache(IInstallationFiles files) : IDisposable
{
    private const int MaximumOpenArchives = 16;
    private sealed record Entry(string Path, ArchiveFile File);

    private readonly Lock _gate = new();
    private readonly LinkedList<Entry> _recent = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _paths = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private bool _closed;

    internal static ArchiveFile Open(IInstallationFiles files, string path, ArchiveFileCache? cache)
    {
        return cache?.Open(path) ?? new(files, path);
    }

    private ArchiveFile Open(string path)
    {
        if (Volatile.Read(ref _closed))
            return new(files, path);

        var version = files.ArchiveVersion(path);
        LinkedListNode<Entry>? node;
        lock (_gate)
        {
            if (_closed)
                return new(files, path);

            node = _paths.GetValueOrDefault(path);
            if (node is not null && node.Value.File.Version != version)
            {
                Remove(node);
                node = null;
            }

            if (version is null)
                return new(files, path);

            if (node is not null)
            {
                _recent.Remove(node);
                _recent.AddFirst(node);
            }
            else
            {
                if (_recent.Count == MaximumOpenArchives)
                {
                    var oldest = _recent.Last;
                    while (oldest is not null && !oldest.Value.File.Idle)
                        oldest = oldest.Previous;

                    if (oldest is null)
                        return new(files, path);

                    Remove(oldest);
                }

                node = _recent.AddFirst(new Entry(path, new(files, path, version)));
                _paths.Add(path, node);
            }

            node.Value.File.Retain();
        }

        try
        {
            // Readers opening the same file share one open. Other files can open and read concurrently.
            node.Value.File.EnsureOpen();

            return node.Value.File;
        }
        catch
        {
            lock (_gate)
                if (node.List is not null)
                    Remove(node);

            node.Value.File.Dispose();
            throw;
        }
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        _recent.Remove(node);
        _paths.Remove(node.Value.Path);
        node.Value.File.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            while (_recent.Last is { } oldest)
                Remove(oldest);
        }
    }

    internal sealed class ArchiveFile : IDisposable
    {
        private sealed record OpenFile(FileStream Stream)
        {
            internal SafeFileHandle Handle { get; } = Stream.SafeFileHandle;
        }

        private readonly Lazy<OpenFile> _file;
        // Each resident file has one cache reference plus one for each active reader.
        private int _references = 1;
        internal ArchiveFileVersion? Version { get; }
        internal bool Idle => Volatile.Read(ref _references) == 1;
        internal SafeFileHandle Handle => _file.Value.Handle;

        internal ArchiveFile(IInstallationFiles files, string path, ArchiveFileVersion? version = null)
        {
            Version = version;
            _file = new(Open);

            OpenFile Open()
            {
                return new(version.HasValue ? files.OpenArchiveRead(path) : files.OpenRead(path));
            }
        }

        internal void EnsureOpen()
        {
            _ = _file.Value;
        }

        internal void Retain()
        {
            Interlocked.Increment(ref _references);
        }

        internal byte[] ReadBytes(long offset, int length)
        {
            var bytes = new byte[length];
            int completed = 0;
            while (completed < length)
            {
                int read = RandomAccess.Read(Handle, bytes.AsSpan(completed), offset + completed);
                if (read == 0)
                    throw new EndOfStreamException();

                completed += read;
            }

            return bytes;
        }

        public void Dispose()
        {
            if (Interlocked.Decrement(ref _references) == 0 && _file.IsValueCreated)
                _file.Value.Stream.Dispose();
        }
    }
}
