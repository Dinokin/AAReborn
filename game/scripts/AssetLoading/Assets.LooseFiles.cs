using AAReborn.AssetLoading.Cache;
using AAReborn.Storage.Installation;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    [ThreadStatic] private static CharacterFiles? _characterFiles;

    internal static CharacterFiles ShareCharacterFiles()
    {
        return _characterFiles ??= new CharacterFiles();
    }

    internal byte[]? ReadSharedFile(string path, int maximumBytes) => _installation?.ReadLoose(path, maximumBytes, true);

    internal IEnumerable<string> DataFileNames(string relative) => _installation?.DataFileNames(relative) ?? [];

    internal byte[]? ReadDataFile(string relative, bool optional = false) => ReportIfMissing(_installation?.ReadDataFile(relative), relative, optional: optional);

    internal byte[]? ReadSharedDataFile(string relative) => _installation?.ReadDataFile(relative, true);

    internal byte[]? ReadFaceNames()
    {
        if (_installation is null)
            return null;

        try
        {
            return _installation.ReadLoose(Path.Combine(_installation.Files.DataDirectory, "aaface-items.txt"));
        }
        catch (Exception error) when (IsAssetError(error))
        {
            return null;
        }
    }

    internal sealed class CharacterFiles
    {
        internal readonly Dictionary<string, Lazy<byte[]?>> Reads = new(StringComparer.Ordinal);
    }

    private sealed partial class Installation
    {
        private volatile SetListing? _setListing;

        public IEnumerable<string> DataFileNames(string relative)
        {
            string? directory = ResolveLoosePath(DataPath, relative);

            if (directory is null || !Files.DirectoryExists(directory))
                return [];

            return Files.FilesIn(directory).Select(static path => Path.GetFileName(path));
        }

        public byte[]? ReadDataFile(string relative, bool shareBytes = false)
        {
            string? path = ResolveLoosePath(DataPath, relative);

            byte[]? bytes = path is null ? null : ReadLoose(path, shareBytes: shareBytes);
            Recording?.RecordData(relative, bytes);

            return bytes;
        }

        private string? ResolveLoosePath(string root, string relative)
        {
            string normalized = relative.Replace('\\', '/');
            string[] parts = normalized.Split('/');

            foreach (string part in parts)
            {
                if (!IsLeaf(part) || InvalidLooseName(part))
                    return null;
            }

            return Files.ResolveLoosePath(root, parts);
        }

        private static bool IsLeaf(string name) => name.Length > 0 && name is not ("." or "..") && name.AsSpan().IndexOfAny('/', '\\', ':') < 0;

        private static bool InvalidLooseName(string name) => name.AsSpan().IndexOfAny("\0*?\"<>|") >= 0;

        private string[] EnabledSets()
        {
            string? directory = Files.ResolveLoosePath(DataPath, ["sets"]);

            if (directory is null)
            {
                _setListing = null;

                return [];
            }

            IReadOnlyList<InstallationEntry>? snapshot = Files is AndroidInstallationFiles ? Files.List(directory) : null;
            DateTime modified = snapshot is null ? Files.ModifiedUtc(directory) : default;

            if (_setListing is { } current && current.Directory == directory && current.Modified == modified && ReferenceEquals(current.Snapshot, snapshot) && (snapshot is not null || modified > DateTime.UnixEpoch))
                return current.Roots;

            string[] roots = (snapshot ?? Files.List(directory)).Where(IsEnabled).Select(static entry => entry.Path).OrderBy(static path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase).ToArray();
            _setListing = new SetListing(directory, modified, snapshot, roots);

            return roots;

            static bool IsEnabled(InstallationEntry entry) => entry.IsDirectory && Path.GetFileName(entry.Path).StartsWith('!');
        }

        private IEnumerable<string> LooseMemberPacks(string prefix, string name)
        {
            IEnumerable<string> roots =
            [
                DataPath,
                .. EnabledSets()
            ];

            foreach (string root in roots)
            {
                foreach (string directory in Files.DirectoriesIn(root).Order(StringComparer.OrdinalIgnoreCase))
                {
                    string pack = Path.GetFileName(directory);

                    if (pack.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && ResolveLoosePath(directory, name) is { } member && Files.FileExists(member))
                        yield return pack;
                }
            }
        }

        private byte[]? ReadLooseMember(string pack, string member, bool shareBytes = false)
        {
            if (!IsLeaf(pack) || !IsLeaf(member))
                throw new ArgumentException("Invalid AA2 archive or member name.");

            if (InvalidLooseName(pack) || InvalidLooseName(member))
                return null;

            ReadOnlySpan<string> parts =
            [
                pack,
                member
            ];

            string? path = Files.ResolveLoosePath(DataPath, parts);

            if (path is not null && ReadLoose(path, shareBytes: shareBytes) is { } unpacked)
                return unpacked;

            foreach (string directory in EnabledSets())
            {
                string? resolved = Files.ResolveLoosePath(directory, parts);

                if (resolved is not null && ReadLoose(resolved, shareBytes: shareBytes) is { } shadowed)
                    return shadowed;
            }

            return null;
        }

        internal byte[]? ReadLoose(string path, int? maximumBytes = null, bool shareBytes = false)
        {
            if (!shareBytes || maximumBytes.HasValue || _assetCharacter is null)
                return ReadLooseFile(path, maximumBytes ?? Array.MaxLength, shareBytes);

            // Preparation and assembly can overlap. Share each read only for the current character build.
            Dictionary<string, Lazy<byte[]?>> reads = ShareCharacterFiles().Reads;
            Lazy<byte[]?> read;

            lock (reads)
            {
                if (!reads.TryGetValue(path, out read!))
                {
                    read = PrepareLooseRead(path);
                    reads.Add(path, read);
                }
            }

            try
            {
                return read.Value;
            }
            finally
            {
                if (!read.IsValueCreated || read.Value is null)
                    lock (reads)
                    {
                        if (reads.GetValueOrDefault(path) == read)
                            reads.Remove(path);
                    }
            }
        }

        private Lazy<byte[]?> PrepareLooseRead(string path)
        {
            return new Lazy<byte[]?>(Read);

            byte[]? Read() => ReadLooseFile(path, Array.MaxLength, true);
        }

        private byte[]? ReadLooseFile(string path, int maximumBytes, bool shareBytes)
        {
            using FileStream? stream = Files.OpenLoose(path);

            if (stream is null)
                return null;

            long length = stream.Length;

            if (length > maximumBytes)
            {
                var oversizedAssetMessage = $"Asset exceeds the supported size: {Path.GetFileName(path)}.";

                throw new InvalidDataException(oversizedAssetMessage);
            }

            DateTime modified;

            try
            {
                modified = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return ReadBytes();
            }

            if (modified <= DateTime.UnixEpoch)
                return ReadBytes();

            // Android document listings can keep an old timestamp. Use the opened file for revision checks.
            var key = new AssetByteCache.Key(AssetByteCache.Source.LooseFile, OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path);

            return shareBytes ? Cache.ReadShared(key, (int)length, ReadBytes, modified.Ticks) : Cache.Read(key, (int)length, ReadBytes, modified.Ticks);

            byte[] ReadBytes()
            {
                byte[] bytes = GC.AllocateUninitializedArray<byte>((int)length);
                stream.ReadExactly(bytes);

                return bytes;
            }
        }

        private sealed record SetListing(string Directory, DateTime Modified, IReadOnlyList<InstallationEntry>? Snapshot, string[] Roots);
    }
}