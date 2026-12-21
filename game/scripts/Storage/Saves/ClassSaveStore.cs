using System.Security.Cryptography;
using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Saves;

internal static class ClassSaveStore
{
    private const string Extension = ".sav";
    private static readonly Lock CatalogGate = new();
    private static Dictionary<string, CatalogEntry> _catalog = [];
    private static string Folder => Path.Combine(Assets.DataDirectory, "save", "class");

    internal static bool HasSaves()
    {
        try
        {
            if (!Assets.Files.DirectoryExists(Folder))
                return Assets.Files.FileExists(Folder);

            return Assets.Files.TryVisibleFilesIn(Folder)?.Any(IsUnlinkedSave) ?? true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static List<ClassSaveSummary> Catalog()
    {
        IInstallationFiles files = Assets.Files;
        string folder = Path.Combine(files.DataDirectory, "save", "class");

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
                        ClassData details = record.SavedClass;
                        int girls = details.Roster.Values.Count(static member => member.Gender == 1);
                        entry = new CatalogEntry(digest.ToArray(), new ClassSaveSummary(record.Id, savedAt, record.PlaytimeMs, details.University, details.Year, details.ClassNumber, details.Roster.Count - girls, girls));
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
                Trailer = new ClassSaveTrailer(record.Resume ?? new ClassSaveResume(CampusPeriod.Home), AauClassStorageJson.Merge(record.ModuleState, imported))
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return record;
        }
    }

    internal static Task<Publication> WriteAsync(string id, byte[] snapshot, SaveExpectation expected, bool overwrite)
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
                    if (ReadPath(files, path, id) is null)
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

            try
            {
                state = ClassSaveFile.Validate(snapshot, expected);
            }
            catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException)
            {
                return new Publication(Error.InvalidData);
            }

            var pending = $"{path}.{Guid.NewGuid():N}.tmp";

            try
            {
                files.CreateDirectory(Path.GetDirectoryName(path)!);
                files.WriteNewFile(pending, snapshot);
                files.MoveFile(pending, path, overwrite);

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

    internal static bool ValidName(string id)
    {
        return id.Length > 0 && id is not ("." or "..") && id.AsSpan().IndexOfAny("/\\:*?\"<>|") < 0 && id.All(character => !char.IsControl(character));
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

    private static string SavePath(IInstallationFiles files, string id)
    {
        string folder = Path.Combine(files.DataDirectory, "save", "class");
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