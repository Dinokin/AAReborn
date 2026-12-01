namespace AAReborn.AssetLoading;

internal sealed class AssetByteCache
{
    internal const int DefaultSizeMiB = 96;
    private const long BytesPerMiB = 1024L * 1024;

    internal enum Source
    {
        ArchiveMember,
        PpxChunk,
        LooseFile
    }

    internal readonly record struct Key(Source Kind, string Path, long Offset = 0);

    private sealed class Entry(Key key, int length, long version) : IComparable<Entry>
    {
        internal Key Key { get; } = key;
        internal int Length { get; } = length;
        internal long Version { get; } = version;
        internal long Reads;
        internal long LastRead;
        internal volatile byte[]? Bytes;

        public int CompareTo(Entry? other)
        {
            if (other is null)
                return 1;

            int byFrequency = Reads.CompareTo(other.Reads);

            return byFrequency != 0 ? byFrequency : LastRead.CompareTo(other.LastRead);
        }
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<Key, Entry> _entries = [];
    private readonly Dictionary<Key, long> _recentReads = [];
    private readonly SortedSet<Entry> _resident = [];
    private long _sequence;
    private long _retainedBytes;
    private long _capacity;
    private bool _closed;

    internal void SetSizeMiB(int sizeMiB)
    {
        lock (_gate)
        {
            if (_closed)
                return;

            _capacity = sizeMiB * BytesPerMiB;
            if (_capacity == 0)
            {
                _entries.Clear();
                _recentReads.Clear();
                _resident.Clear();
                _retainedBytes = 0;
            }
            else
            {
                TrimTo(_capacity);
            }
        }
    }

    internal void Close()
    {
        lock (_gate)
        {
            SetSizeMiB(0);
            _closed = true;
        }
    }

    internal byte[] Read(Key key, int length, Func<byte[]> load, long version = 0)
    {
        Entry? entry;
        lock (_gate)
        {
            entry = _entries.GetValueOrDefault(key);
            if (entry is not null && (entry.Version != version || entry.Length != length))
            {
                if (entry.Bytes is not null)
                    Evict(entry);
                _entries.Remove(key);
                entry = null;
            }

            if (length > 0 && length <= _capacity)
            {
                if (entry is null)
                {
                    _recentReads.Remove(key, out long previousReads);
                    entry = new(key, length, version) { Reads = previousReads };
                    _entries.Add(key, entry);
                }

                if (entry.Bytes is not null)
                    _resident.Remove(entry);
                entry.Reads++;
                entry.LastRead = ++_sequence;
                if (entry.Bytes is not null)
                    _resident.Add(entry);
            }
            else
            {
                entry = null;
            }
        }

        if (entry is null)
            return load();

        byte[] bytes;
        lock (entry)
        {
            if (entry.Bytes is { } cached)
            {
                bytes = cached;
            }
            else
            {
                try
                {
                    bytes = load();
                }
                catch
                {
                    lock (_gate)
                    {
                        if (_entries.GetValueOrDefault(key) == entry)
                            _entries.Remove(key);
                    }
                    throw;
                }
                lock (_gate)
                {
                    if (_entries.GetValueOrDefault(key) != entry)
                        return bytes;
                    if (entry.Length > _capacity)
                    {
                        _entries.Remove(key);

                        return bytes;
                    }

                    Admit(entry, bytes);
                    if (entry.Bytes is null)
                        return bytes;
                }
            }
        }

        // Only the decoder sees whole chunks. File callers own and may modify their arrays.
        return key.Kind == Source.PpxChunk ? bytes : (byte[])bytes.Clone();
    }

    private void Admit(Entry entry, byte[] bytes)
    {
        long target = _capacity - entry.Length;
        long needed = _retainedBytes - target;
        if (needed > 0)
        {
            // A single cold file must not displace several more frequently used files.
            foreach (var resident in _resident)
            {
                if (resident.CompareTo(entry) > 0)
                {
                    RememberReads(entry);

                    return;
                }

                needed -= resident.Length;
                if (needed <= 0)
                    break;
            }
            TrimTo(target);
        }

        entry.Bytes = bytes;
        _retainedBytes += entry.Length;
        _resident.Add(entry);
    }

    private void TrimTo(long target)
    {
        while (_retainedBytes > target)
            Evict(_resident.Min!);
    }

    private void Evict(Entry entry)
    {
        _resident.Remove(entry);
        _retainedBytes -= entry.Length;
        entry.Bytes = null;
        RememberReads(entry);
    }

    private void RememberReads(Entry entry)
    {
        _entries.Remove(entry.Key);
        // Remember repeat misses without keeping a history of every file the game has ever read.
        if (_recentReads.Count >= Math.Max(1, _resident.Count))
            _recentReads.Clear();
        _recentReads[entry.Key] = entry.Reads;
    }
}
