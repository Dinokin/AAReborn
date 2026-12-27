using System.Security.Cryptography;
using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Saves;

internal sealed record ClassSaveSummary(string Id, long SavedAt, long PlaytimeMs, string University, int Year, int ClassNumber, int Boys, int Girls);
internal readonly record struct SaveExpectation(CampusPeriod? Period, CampusSnapshotStatus Status, bool HasModules);

internal static class ClassSaveStore
{
    private const string Extension = ".sav";
    private static readonly Lock CatalogGate = new();
    private static Dictionary<string, CatalogEntry> _catalog = [];

    internal static bool HasSaves()
    {
        try
        {
            IInstallationFiles files = Assets.Files;
            string folder = SaveFolder(files);

            if (!files.DirectoryExists(folder))
                return files.FileExists(folder);

            return files.TryVisibleFilesIn(folder)?.Any(IsUnlinkedSave) ?? true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static List<ClassSaveSummary> Catalog()
    {
        IInstallationFiles files = Assets.Files;
        string folder = SaveFolder(files);

        lock (CatalogGate)
        {
            var records = new List<ClassSaveSummary>(_catalog.Count);
            var current = new Dictionary<string, CatalogEntry>(_catalog.Count, StringComparer.Ordinal);
            byte[] buffer = [];
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];

            foreach (string path in (files.TryVisibleFilesIn(folder) ?? []).Where(static path => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
            {
                try
                {
                    if (files.IsLink(path))
                        continue;

                    using FileStream stream = files.OpenRead(path);

                    long fileSize = stream.Length;

                    if (fileSize > Array.MaxLength)
                        continue;

                    var length = (int)fileSize;

                    if (buffer.Length < length)
                        buffer = GC.AllocateUninitializedArray<byte>(length);

                    Memory<byte> bytes = buffer.AsMemory(0, length);
                    stream.ReadExactly(bytes.Span);
                    SHA256.HashData(bytes.Span, digest);
                    long savedAt = new DateTimeOffset(files.ModifiedUtc(path)).ToUnixTimeSeconds();

                    if (!_catalog.TryGetValue(path, out CatalogEntry? entry) || !digest.SequenceEqual(entry.Digest))
                    {
                        ClassSave record = ClassSaveFile.Read(bytes, Path.GetFileNameWithoutExtension(path), savedAt);
                        entry = Summarize(record, digest.ToArray());
                    }
                    else if (entry.Summary.SavedAt != savedAt)
                    {
                        entry = entry with
                        {
                            Summary = entry.Summary with
                            {
                                SavedAt = savedAt
                            }
                        };
                    }

                    current.Add(path, entry);
                    records.Add(entry.Summary);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
                {
                }
            }

            _catalog = current;

            return records;
        }
    }

    private static CatalogEntry Summarize(ClassSave record, byte[] digest)
    {
        ClassData details = record.SavedClass;
        int girls = details.Roster.Values.Count(static member => member.Gender == 1);

        return new CatalogEntry(digest, new ClassSaveSummary(record.Id, record.SavedAt, record.PlaytimeMs, details.University, details.Year, details.ClassNumber, details.Roster.Count - girls, girls));
    }

    internal static ClassSave? Read(string id)
    {
        if (!ValidName(id))
            return null;

        string path = SavePath(Assets.Files, id);
        ClassSave? record = ReadPath(Assets.Files, path, id);

        if (record is null || record.ModuleState is { HasStoredModuleValues: true })
            return record;

        string sidecar = Path.ChangeExtension(path, ".json");

        try
        {
            if (!Assets.Files.FileExists(sidecar) || Assets.Files.IsLink(sidecar))
                return record;

            using FileStream stream = Assets.Files.OpenRead(sidecar);

            if (stream.Length == 0 || AauClassStorageJson.Read(stream, record.SavedClass) is not { } imported)
                return record;

            return record with
            {
                Trailer = new ClassSaveTrailer(record.Resume ?? new ClassSaveResume(CampusPeriod.Home), MergeModuleStorage(record.ModuleState, imported))
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return record;
        }
    }

    private static AauModuleSave MergeModuleStorage(AauModuleSave? saved, AauModuleSave imported)
    {
        if (saved is null)
            return imported;

        var members = new Dictionary<int, AauModuleMemberSave>(saved.Members);

        foreach ((int seat, AauModuleMemberSave member) in imported.Members)
        {
            members[seat] = members.TryGetValue(seat, out AauModuleMemberSave? existing)
                ? existing with
                {
                    CardStorage = AddMissing(existing.CardStorage, member.CardStorage),
                    ActiveStyle = existing.ActiveStyle == 0 ? member.ActiveStyle : existing.ActiveStyle,
                    Modifiers = AddMissing(existing.Modifiers, member.Modifiers)
                }
                : member;
        }

        return saved with
        {
            ClassStorage = AddMissing(saved.ClassStorage, imported.ClassStorage),
            Members = members
        };

        static IReadOnlyDictionary<string, T> AddMissing<T>(IReadOnlyDictionary<string, T> current, IReadOnlyDictionary<string, T> additions)
        {
            if (current.Count == 0)
                return additions;

            if (additions.Count == 0)
                return current;

            var combined = new Dictionary<string, T>(current, StringComparer.Ordinal);

            foreach ((string key, T entry) in additions)
                combined.TryAdd(key, entry);

            return combined;
        }
    }

    private static ClassSave ValidatePublication(ReadOnlyMemory<byte> bytes, SaveExpectation expected, string id)
    {
        ClassSave encoded = ClassSaveFile.Read(bytes, id, 0);

        if (encoded.Resume?.SnapshotStatus != expected.Status || encoded.Resume.Period != expected.Period || (expected.HasModules && encoded.ModuleState is null))
            throw new InvalidDataException("The encoded save is missing class resume state.");

        return encoded;
    }

    internal static Task<Publication> WriteAsync(string id, ReadOnlyMemory<byte> snapshot, SaveExpectation expected, bool overwrite)
    {
        if (!ValidName(id))
            return Task.FromResult(new Publication(Error.InvalidData));

        IInstallationFiles files = Assets.Files;

        return Task.Run(Write);

        Publication Write()
        {
            string path;

            try
            {
                path = SavePath(files, id);

                if (files.FileExists(path))
                {
                    if (!ValidExisting(files, path, id))
                        return new Publication(Error.FileCorrupt);

                    if (!overwrite)
                        return new Publication(Error.AlreadyExists);
                }
            }
            catch (UnauthorizedAccessException)
            {
                return new Publication(Error.FileNoPermission);
            }
            catch (IOException)
            {
                return new Publication(Error.FileCantRead);
            }

            NativeClassState state;
            CatalogEntry published;

            try
            {
                ClassSave verified = ValidatePublication(snapshot, expected, Path.GetFileNameWithoutExtension(path));
                state = verified.SavedClass.NativeState!;
                published = Summarize(verified, SHA256.HashData(snapshot.Span));
            }
            catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException)
            {
                return new Publication(Error.InvalidData);
            }

            var pending = $"{path}.{Guid.NewGuid():N}.tmp";

            try
            {
                files.CreateDirectory(Path.GetDirectoryName(path)!);
                files.WriteNewFile(pending, snapshot.Span);
                files.MoveFile(pending, path, overwrite);

                lock (CatalogGate)
                {
                    _catalog[path] = published;
                }

                return new Publication(Error.Ok, state);
            }
            catch (UnauthorizedAccessException)
            {
                return new Publication(Error.FileNoPermission);
            }
            catch (IOException) when (!overwrite && files.FileExists(path))
            {
                return new Publication(Error.AlreadyExists);
            }
            catch (IOException)
            {
                return new Publication(Error.FileCantWrite);
            }
            finally
            {
                files.TryDeleteFile(pending);
            }
        }
    }

    internal static Error Erase(string id)
    {
        if (!ValidName(id))
            return Error.FileNotFound;

        try
        {
            string path = SavePath(Assets.Files, id);

            if (ReadPath(Assets.Files, path, id) is null)
                return Error.FileNotFound;

            Assets.Files.DeleteFile(path);

            return Error.Ok;
        }
        catch (UnauthorizedAccessException)
        {
            return Error.FileNoPermission;
        }
        catch (IOException)
        {
            return Error.FileCantWrite;
        }
    }

    private static bool ValidName(string id)
    {
        return id.Length > 0 && id is not ("." or "..") && id.AsSpan().IndexOfAny("/\\:*?\"<>|") < 0 && id.All(character => !char.IsControl(character));
    }

    private static bool ValidExisting(IInstallationFiles files, string path, string id)
    {
        CatalogEntry? known;

        lock (CatalogGate)
        {
            known = _catalog.GetValueOrDefault(path);
        }

        if (known is null)
            return ReadPath(files, path, id) is not null;

        try
        {
            if (files.IsLink(path))
                return false;

            using FileStream stream = files.OpenRead(path);
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(stream, digest);

            if (digest.SequenceEqual(known.Digest))
                return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return false;
        }

        return ReadPath(files, path, id) is not null;
    }

    private static ClassSave? ReadPath(IInstallationFiles files, string path, string id)
    {
        try
        {
            if (!files.FileExists(path) || files.IsLink(path))
                return null;

            using FileStream stream = files.OpenRead(path);

            long length = stream.Length;

            if (length > Array.MaxLength)
                return null;

            var bytes = new byte[(int)length];
            stream.ReadExactly(bytes);
            long savedAt = new DateTimeOffset(files.ModifiedUtc(path)).ToUnixTimeSeconds();

            return ClassSaveFile.Read(bytes, id, savedAt);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return null;
        }
    }

    private static string SaveFolder(IInstallationFiles files) => Path.Combine(files.DataDirectory, "save", "class");

    private static string SavePath(IInstallationFiles files, string id)
    {
        string folder = SaveFolder(files);
        string name = id + Extension;
        string? exact = null;
        string? fallback = null;

        foreach (string path in files.TryVisibleFilesIn(folder) ?? [])
        {
            string filename = Path.GetFileName(path);

            if (filename == name)
                exact = filename;
            else if (filename.Equals(name, StringComparison.OrdinalIgnoreCase) && (fallback is null || string.CompareOrdinal(filename, fallback) < 0))
                fallback = filename;
        }

        return Path.Combine(folder, exact ?? fallback ?? name);
    }

    private static bool IsUnlinkedSave(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && !Assets.Files.IsLink(path);
    private sealed record CatalogEntry(byte[] Digest, ClassSaveSummary Summary);

    internal readonly record struct Publication(Error Status, NativeClassState? State = null);
}