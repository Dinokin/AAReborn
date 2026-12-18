using System.Security.Cryptography;
using AAReborn.Storage.Installation;
using Microsoft.Win32.SafeHandles;

namespace AAReborn.Formats.Original.Archives;

internal sealed class ArchiveFileCache : IDisposable
{
    private const int ReservedDescriptors = 64;
    private const int WindowsTooManyOpenFiles = 4;
    private const int UnixSystemFileLimit = 23;
    private const int UnixProcessFileLimit = 24;
    private readonly IInstallationFiles _files;
    private readonly Lock _gate = new();
    private readonly LinkedList<ArchiveFile> _resident = new();
    private readonly Dictionary<string, ArchiveSource> _sources = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private int _capacity;
    private int _owners = 1;
    private volatile bool _stopWarming;
    private Task _warming = Task.CompletedTask;

    internal ArchiveFileCache(IInstallationFiles files)
    {
        _files = files;
        List<string> pp = [];
        List<string> ppx = [];

        foreach (string path in files.FilesIn(files.DataDirectory))
        {
            if (path.EndsWith(".pp", StringComparison.OrdinalIgnoreCase))
                pp.Add(path);
            else if (path.EndsWith(".ppx", StringComparison.OrdinalIgnoreCase))
                ppx.Add(path);
            else
                continue;

            _sources.Add(path, new ArchiveSource(path));
        }

        if (_sources.Count == 0)
            throw new InvalidDataException($"The configured AA2 data folder is missing or contains no .pp/.ppx archives:\n{files.DataDirectory}");

        // DEVIATION: original Reborn cache followed replacement paths; now handles survive class changes. Reason: active readers must keep the same directory and bytes.
        PpPaths = [.. pp];
        PpxPaths = [.. ppx];
        long available = AvailableDescriptors();
        _capacity = _sources.Count > available ? (int)Math.Max(1, available) : int.MaxValue;
    }

    internal string[] PpPaths { get; }
    internal string[] PpxPaths { get; }

    public void Dispose()
    {
        lock (_gate)
        {
            if (--_owners == 0)
                TrimIdle(0);
        }
    }

    private static long AvailableDescriptors()
    {
        if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsLinux())
            return long.MaxValue;

        const string limitName = "Max open files";

        try
        {
            foreach (string line in File.ReadLines("/proc/self/limits"))
            {
                if (!line.StartsWith(limitName, StringComparison.Ordinal))
                    continue;

                ReadOnlySpan<char> limits = line.AsSpan(limitName.Length).TrimStart();
                int separator = limits.IndexOf(' ');

                if (separator >= 0 && long.TryParse(limits[..separator], out long softLimit))
                    return softLimit - Directory.GetFileSystemEntries("/proc/self/fd").Length - ReservedDescriptors;

                break;
            }
        }
        catch (IOException error) when (IsDescriptorPressure(error))
        {
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Providers without procfs can still report descriptor pressure on open.
        }

        return long.MaxValue;
    }

    internal void StartWarming(CancellationToken cancellation)
    {
        if (PpPaths.Length > 0 && _capacity == int.MaxValue)
            _warming = Task.Run(() => WarmPpFiles(cancellation));
    }

    private void WarmPpFiles(CancellationToken cancellation)
    {
        foreach (string path in PpPaths)
        {
            if (_stopWarming || cancellation.IsCancellationRequested)
                return;

            try
            {
                using ArchiveFile file = Open(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // An optional PP can be retried when its member is requested.
            }
        }
    }

    internal void StopWarming()
    {
        _stopWarming = true;
        _warming.GetAwaiter().GetResult();
    }

    internal void Retain()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_owners == 0, this);
            _owners++;
        }
    }

    internal ArchiveFile Open(string path)
    {
        try
        {
            return Acquire(_sources[path]);
        }
        catch (IOException error) when (IsDescriptorPressure(error) || AvailableDescriptors() <= 0)
        {
            lock (_gate)
            {
                _stopWarming = true;
                _capacity = Math.Min(_capacity, Math.Max(1, _resident.Count / 2));
                TrimIdle(_capacity - 1);
            }

            return Acquire(_sources[path]);
        }
    }

    private static bool IsDescriptorPressure(IOException error)
    {
        const int nativeErrorMask = ushort.MaxValue;
        int code = error.HResult & nativeErrorMask;

        return OperatingSystem.IsWindows() ? code == WindowsTooManyOpenFiles : code is UnixProcessFileLimit or UnixSystemFileLimit;
    }

    private ArchiveFile Acquire(ArchiveSource source)
    {
        ArchiveFile file;

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_owners == 0, this);

            if (source.Resident is { } node)
            {
                file = node.Value;

                if (_capacity != int.MaxValue)
                {
                    _resident.Remove(node);
                    _resident.AddFirst(node);
                }
            }
            else
            {
                TrimIdle(_capacity - 1);
                file = new ArchiveFile(this, source);
                source.Resident = _resident.AddFirst(file);
            }

            file.Readers++;
        }

        try
        {
            // Lazy shares the physical open while other archives remain independently readable.
            _ = file.Stream;

            return file;
        }
        catch
        {
            lock (_gate)
            {
                file.Readers--;

                if (source.Resident?.Value == file)
                    Remove(source.Resident);
            }

            throw;
        }
    }

    private void TrimIdle(int target)
    {
        LinkedListNode<ArchiveFile>? node = _resident.Last;

        while (_resident.Count > target && node is not null)
        {
            LinkedListNode<ArchiveFile>? previous = node.Previous;

            if (node.Value.Readers == 0)
                Remove(node);

            node = previous;
        }
    }

    private void Remove(LinkedListNode<ArchiveFile> node)
    {
        _resident.Remove(node);
        node.Value.Source.Resident = null;
        node.Value.Close(_owners > 0);
    }

    private void Release(ArchiveFile file)
    {
        lock (_gate)
        {
            file.Readers--;

            if (file.Readers == 0 && (_owners == 0 || _resident.Count > _capacity))
                Remove(file.Source.Resident!);
        }
    }

    internal sealed class ArchiveSource(string path)
    {
        private byte[]? _digest;
        private DirectoryRange? _directory;
        private DateTime? _modifiedUtc;
        private bool _unreadableDirectory;
        internal LinkedListNode<ArchiveFile>? Resident { get; set; }
        internal long Length { get; private set; } = -1;

        internal FileStream Open(IInstallationFiles files)
        {
            FileStream stream = files.OpenArchiveRead(path);

            try
            {
                long length = stream.Length;

                if (Length >= 0 && (Length != length || _unreadableDirectory || (_modifiedUtc.HasValue && File.GetLastWriteTimeUtc(stream.SafeFileHandle) != _modifiedUtc) || (_digest is not null && !_digest.AsSpan().SequenceEqual(HashDirectory(stream, _directory!)))))
                    throw new InvalidDataException($"Archive '{Path.GetFileName(path)}' changed. Reopen the AA2 installation.");

                Length = length;

                return stream;
            }
            catch
            {
                stream.Dispose();

                throw;
            }
        }

        internal void RememberDirectory(long headerSize, long tableOffset)
        {
            _directory = new DirectoryRange(headerSize, tableOffset);
        }

        internal void CaptureIdentity(FileStream stream)
        {
            try
            {
                // Capture the old descriptor before eviction. An Android provider can cache metadata for the path.
                if (!OperatingSystem.IsAndroid())
                    _modifiedUtc ??= File.GetLastWriteTimeUtc(stream.SafeFileHandle);

                if (_directory is not null)
                    _digest ??= HashDirectory(stream, _directory);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _unreadableDirectory = true;
            }
        }

        private static byte[] HashDirectory(FileStream stream, DirectoryRange directory)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Append(0, directory.HeaderSize);
            Append(directory.TableOffset, stream.Length - directory.TableOffset);

            return hash.GetHashAndReset();

            void Append(long offset, long length)
            {
                Span<byte> buffer = stackalloc byte[8192];

                while (length > 0)
                {
                    int count = RandomAccess.Read(stream.SafeFileHandle, buffer[..(int)Math.Min(length, buffer.Length)], offset);

                    if (count == 0)
                        throw new EndOfStreamException();

                    hash.AppendData(buffer[..count]);
                    offset += count;
                    length -= count;
                }
            }
        }

        private sealed record DirectoryRange(long HeaderSize, long TableOffset);
    }

    internal sealed class ArchiveFile(ArchiveFileCache cache, ArchiveSource source) : IDisposable
    {
        private readonly Lazy<OpenFile> _opened = new(() => new OpenFile(source.Open(cache._files)));
        internal ArchiveSource Source { get; } = source;
        internal FileStream Stream => _opened.Value.Stream;
        internal long Length => Source.Length;
        internal int Readers { get; set; }

        public void Dispose()
        {
            cache.Release(this);
        }

        internal byte[] ReadBytes(long offset, int length)
        {
            byte[] bytes = GC.AllocateUninitializedArray<byte>(length);
            ReadExactly(offset, bytes);

            return bytes;
        }

        internal void ReadExactly(long offset, Span<byte> bytes)
        {
            SafeFileHandle handle = _opened.Value.Handle;
            var completed = 0;

            while (completed < bytes.Length)
            {
                int read = RandomAccess.Read(handle, bytes[completed..], offset + completed);

                if (read == 0)
                    throw new EndOfStreamException();

                completed += read;
            }
        }

        internal void Close(bool keepIdentity)
        {
            if (!_opened.IsValueCreated)
                return;

            using FileStream stream = _opened.Value.Stream;

            if (keepIdentity)
                Source.CaptureIdentity(stream);
        }

        private sealed record OpenFile(FileStream Stream)
        {
            internal SafeFileHandle Handle { get; } = Stream.SafeFileHandle;
        }
    }
}