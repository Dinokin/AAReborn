using AAReborn.AssetLoading;
using AAReborn.Storage.Cache;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private sealed class CacheEntry(string key, int generation)
    {
        private const long WriterBudget = 128L * 1024 * 1024;
        private static readonly Lock Gate = new();
        private static readonly HashSet<string> Pending = [];
        private static readonly Queue<CacheEntry> Writes = new();
        private static long _reserved;
        private static bool _running;

        private readonly string _path = Path.Combine(DiskCache.CharacterDirectory, key + ".bin");
        private long _cost;
        private CharacterSnapshot? _snapshot;
        internal Assets.CharacterDependencies? Dependencies { get; private set; }

        internal CharacterSnapshot? Load(BodyModelKey? body, CampusResources? resources, CancellationToken cancellation)
        {
            if (generation != DiskCache.Generation)
                return null;

            try
            {
                if (File.Exists(_path))
                {
                    CharacterSnapshot snapshot;

                    using (var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.SequentialScan))
                    {
                        snapshot = ReadCacheFile(file, Restore, cancellation);
                    }

                    DiskCache.Touch(_path);

                    return snapshot;
                }
            }
            catch (Exception error) when (CacheFailure(error))
            {
                // Fall through to normal assembly. The next successful write replaces the bad entry.
            }

            lock (Gate)
            {
                if (_reserved < WriterBudget && !Pending.Contains(_path))
                    Dependencies = new Assets.CharacterDependencies();
            }

            return null;

            CharacterSnapshot Restore(BinaryReader reader)
            {
                if (reader.ReadString() != key)
                    throw new InvalidDataException();

                Assets.CharacterDependencies.Validate(reader);

                return CharacterSnapshot.Read(reader, body, resources);
            }
        }

        internal void Schedule(PreparedEncounterModels models, bool outfit)
        {
            if (Dependencies is null || generation != DiskCache.Generation)
                return;

            var snapshot = CharacterSnapshot.Capture(models, outfit);
            _cost = snapshot.CaptureBuffers(models);

            lock (Gate)
            {
                if (_cost > WriterBudget - _reserved || !Pending.Add(_path))
                    return;

                _reserved += _cost;
            }

            try
            {
                snapshot.Textures.Freeze(models.Textures, outfit);
                _snapshot = snapshot;

                lock (Gate)
                {
                    Writes.Enqueue(this);

                    if (!_running)
                    {
                        _running = true;
                        _ = Task.Run(Drain);
                    }
                }
            }
            catch (Exception error) when (CacheFailure(error))
            {
                Release();
            }
        }

        private static void Drain()
        {
            while (true)
            {
                CacheEntry? entry;

                lock (Gate)
                {
                    if (!Writes.TryDequeue(out entry))
                    {
                        _running = false;

                        return;
                    }
                }

                try
                {
                    entry.Save();
                }
                catch (Exception error) when (CacheFailure(error))
                {
                    // A future assembly can try again.
                }
                finally
                {
                    entry.Release();
                }
            }
        }

        private void Release()
        {
            _snapshot = null;

            lock (Gate)
            {
                Pending.Remove(_path);
                _reserved -= _cost;
            }
        }

        private void Save()
        {
            if (generation != DiskCache.Generation)
                return;

            Directory.CreateDirectory(DiskCache.CharacterDirectory);
            var temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
            var published = false;

            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    WriteCacheFile(file, Write);
                }

                published = DiskCache.Publish(temporary, _path, generation);
            }
            finally
            {
                if (!published)
                    File.Delete(temporary);
            }

            void Write(BinaryWriter writer)
            {
                writer.Write(key);
                Dependencies!.Write(writer);
                _snapshot!.Write(writer);
            }
        }

        private static bool CacheFailure(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException or FormatException;
    }
}