namespace AAReborn.AssetLoading.Cache;

internal sealed class AssetByteCache
{
    internal const int DefaultSizeMiB = 128;
    private const long BytesPerMiB = 1024L * 1024;
    private const int GrowthIntervalMs = 10_000;
    private const int PressureCooldownMs = 30_000;
    private const int GrowthDivisor = 4;
    private const int RepeatMissThreshold = 2;
    private readonly Dictionary<Key, Entry> _entries = [];

    private readonly Lock _gate = new();
    private readonly Dictionary<Key, long> _recentReads = [];
    private readonly SortedSet<Entry> _resident = [];
    private readonly List<Entry> _touched = [];
    private long _capacity;
    private bool _closed;
    private long _nextGrowth;
    private int _repeatMisses;
    private Task? _resizeTask;
    private long _retainedBytes;
    private long _sequence;

    private bool Automatic { get; set; }

    internal void Configure(bool automatic, int sizeMiB)
    {
        int initial = automatic ? Math.Min(DefaultSizeMiB, AssetCacheMemory.BudgetMiB()) : sizeMiB;

        lock (_gate)
        {
            Automatic = automatic;
            _repeatMisses = 0;
            _nextGrowth = Environment.TickCount64 + GrowthIntervalMs;
            SetCapacity(initial);
        }
    }

    internal bool CheckMemoryPressure(bool memoryWarning)
    {
        if (!Automatic)
            return memoryWarning;

        int budget = memoryWarning ? 0 : AssetCacheMemory.BudgetMiB();
        UpdateBudget(budget, Environment.TickCount64);

        return budget == 0;
    }

    private void UpdateBudget(int budgetMiB, long now)
    {
        lock (_gate)
        {
            if (!Automatic || _closed)
                return;

            var current = (int)(_capacity / BytesPerMiB);

            if (budgetMiB == 0 || budgetMiB < current)
            {
                _repeatMisses = 0;
                _nextGrowth = now + PressureCooldownMs;
                SetCapacity(budgetMiB);

                return;
            }

            if (now < _nextGrowth || _resizeTask is not null)
                return;

            if (current < DefaultSizeMiB || _repeatMisses >= RepeatMissThreshold)
            {
                int target = Math.Max(DefaultSizeMiB, current + current / GrowthDivisor);
                SetCapacity(Math.Min(budgetMiB, target));
            }

            _repeatMisses = 0;
            _nextGrowth = now + GrowthIntervalMs;
        }
    }

    private void SetCapacity(int sizeMiB)
    {
        long capacity = sizeMiB * BytesPerMiB;

        if (_closed || capacity == _capacity)
            return;

        _capacity = capacity;

        if (_resizeTask is null && (capacity == 0 || _retainedBytes > capacity))
            _resizeTask = Task.Run(Resize);
    }

    internal void Close()
    {
        Task? resizeTask;

        lock (_gate)
        {
            _closed = true;
            _capacity = 0;
            resizeTask = _resizeTask;

            if (resizeTask is null)
                Clear();
        }

        resizeTask?.GetAwaiter().GetResult();
    }

    internal byte[] Read(Key key, int length, Func<byte[]> load, long version = 0)
    {
        CachedRead result = Fetch(key, length, load, version);

        return result.Shared ? (byte[])result.Bytes.Clone() : result.Bytes;
    }

    internal byte[] ReadShared(Key key, int length, Func<byte[]> load, long version = 0) => Fetch(key, length, load, version).Bytes;

    private CachedRead Fetch(Key key, int length, Func<byte[]> load, long version)
    {
        Entry? entry = FindOrCreateEntry(key, length, version);

        if (entry is null)
            return new CachedRead(load(), false);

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
                        if (_resizeTask is null && _entries.GetValueOrDefault(key) == entry)
                            _entries.Remove(key);
                    }

                    throw;
                }

                lock (_gate)
                {
                    if (_resizeTask is not null || _entries.GetValueOrDefault(key) != entry)
                        return new CachedRead(bytes, false);

                    if (entry.Length > _capacity)
                    {
                        _entries.Remove(key);

                        return new CachedRead(bytes, false);
                    }

                    Admit(entry, bytes);

                    if (entry.Bytes is null)
                        return new CachedRead(bytes, false);
                }
            }
        }

        return new CachedRead(bytes, true);
    }

    internal bool CanOffer(Key key, int length)
    {
        lock (_gate)
        {
            return CanAdmit(key, length);
        }
    }

    private bool CanAdmit(Key key, int length) => _resizeTask is null && length > 0 && length <= _capacity - _retainedBytes && !_entries.ContainsKey(key);

    internal void Offer(Key key, ReadOnlySpan<byte> bytes)
    {
        lock (_gate)
        {
            if (!CanAdmit(key, bytes.Length))
                return;

            var entry = new Entry(key, bytes.Length, 0)
            {
                LastRead = ++_sequence
            };

            _entries.Add(key, entry);
            Admit(entry, bytes.ToArray());
        }
    }

    private Entry? FindOrCreateEntry(Key key, int length, long version)
    {
        lock (_gate)
        {
            if (_resizeTask is not null)
                return null;

            Entry? entry = _entries.GetValueOrDefault(key);

            if (entry is not null && (entry.Version != version || entry.Length != length))
            {
                if (entry.Bytes is not null)
                {
                    RestoreOrder();
                    Evict(entry);
                }

                _entries.Remove(key);
                entry = null;
            }

            if (length <= 0 || _capacity == 0)
                return null;

            if (length > _capacity)
            {
                if (Automatic)
                {
                    if (_recentReads.ContainsKey(key))
                        _repeatMisses++;
                    else
                        RememberReads(key, 1);
                }

                return null;
            }

            if (entry is null)
            {
                if (_recentReads.Remove(key, out long previousReads) && Automatic)
                    _repeatMisses++;

                entry = new Entry(key, length, version)
                {
                    Reads = previousReads
                };

                _entries.Add(key, entry);
            }

            // Several requests for the same member need one rank update before eviction.
            if (entry.Bytes is not null && !entry.Touched && _resident.Count + _touched.Count > 1)
            {
                _resident.Remove(entry);
                _touched.Add(entry);
                entry.Touched = true;
            }

            entry.Reads++;
            entry.LastRead = ++_sequence;

            return entry;
        }
    }

    private void Resize()
    {
        while (true)
        {
            long capacity;

            lock (_gate)
            {
                capacity = _capacity;
            }

            // Reads bypass the cache while this task owns its entries.
            if (capacity == 0)
            {
                Clear();
            }
            else
            {
                RestoreOrder();
                TrimTo(capacity);

                // Pending loads can finish without publishing their bytes during the resize.
                foreach ((Key key, Entry entry) in _entries)
                {
                    if (entry.Bytes is null)
                        _entries.Remove(key);
                }
            }

            lock (_gate)
            {
                if (_capacity != capacity)
                    continue;

                _resizeTask = null;

                return;
            }
        }
    }

    private void Clear()
    {
        _entries.Clear();
        _recentReads.Clear();
        _resident.Clear();
        _touched.Clear();
        _retainedBytes = 0;
    }

    private void RestoreOrder()
    {
        foreach (Entry entry in _touched)
        {
            entry.Touched = false;
            _resident.Add(entry);
        }

        _touched.Clear();
    }

    private void Admit(Entry entry, byte[] bytes)
    {
        long target = _capacity - entry.Length;
        long needed = _retainedBytes - target;

        if (needed > 0)
        {
            RestoreOrder();

            // A single cold file must not displace several more frequently used files.
            foreach (Entry resident in _resident)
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

        RememberReads(entry.Key, entry.Reads);
    }

    private void RememberReads(Key key, long reads)
    {
        // Remember repeat misses without keeping a history of every file the game has ever read.
        if (_recentReads.Count >= Math.Max(1, _resident.Count))
            _recentReads.Clear();

        _recentReads[key] = reads;
    }

    private readonly record struct CachedRead(byte[] Bytes, bool Shared);

    internal enum Source
    {
        ArchiveMember,
        LooseFile
    }

    internal readonly record struct Key(Source Kind, string Path, long Offset = 0);

    private sealed class Entry(Key key, int length, long version) : IComparable<Entry>
    {
        internal volatile byte[]? Bytes;
        internal long LastRead;
        internal long Reads;
        internal bool Touched;
        internal Key Key { get; } = key;
        internal int Length { get; } = length;
        internal long Version { get; } = version;

        public int CompareTo(Entry? other)
        {
            if (other is null)
                return 1;

            int byFrequency = Reads.CompareTo(other.Reads);

            return byFrequency != 0 ? byFrequency : LastRead.CompareTo(other.LastRead);
        }
    }
}