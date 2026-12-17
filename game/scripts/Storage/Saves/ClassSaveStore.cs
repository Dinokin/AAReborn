using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Saves;

internal static class ClassSaveStore
{
    private const int MaxSaveBytes = 256 * 1024 * 1024;
    private const string Extension = ".sav";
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
        var records = new List<ClassSaveSummary>();

        foreach (string path in (Assets.Files.TryVisibleFilesIn(Folder) ?? []).Where(path => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            if (Assets.Files.IsLink(path))
                continue;

            if (ReadPath(path, Path.GetFileNameWithoutExtension(path)) is { } record)
            {
                ClassData details = record.SavedClass;
                int girls = details.Roster.Values.Count(member => member.Gender == 1);
                records.Add(new ClassSaveSummary(record.Id, record.SavedAt, record.PlaytimeMs, details.University, details.Year, details.ClassNumber, details.Roster.Count - girls, girls));
            }
        }

        return records;
    }

    internal static ClassSave? Read(string id)
    {
        if (!ValidName(id))
            return null;

        string path = SavePath(id);
        ClassSave? record = ReadPath(path, id);

        if (record is null || record.ModuleState is { HasStoredModuleValues: true })
            return record;

        string sidecar = Path.ChangeExtension(path, ".json");

        try
        {
            if (!Assets.Files.FileExists(sidecar) || Assets.Files.IsLink(sidecar))
                return record;

            using FileStream stream = Assets.Files.OpenRead(sidecar);

            if (stream.Length == 0 || stream.Length > MaxSaveBytes || AauClassStorageJson.Read(stream, record.SavedClass) is not { } imported)
                return record;

            return record with { Trailer = new ClassSaveTrailer(record.Resume ?? new ClassSaveResume(CampusPeriod.Home), AauClassStorageJson.Merge(record.ModuleState, imported)) };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return record;
        }
    }

    internal static Error Preflight(string id, bool overwrite)
    {
        if (!ValidName(id))
            return Error.InvalidData;

        try
        {
            string path = SavePath(id);

            if (!Assets.Files.FileExists(path))
                return Error.Ok;

            if (ReadPath(path, id) is null)
                return Error.FileCorrupt;

            return overwrite ? Error.Ok : Error.AlreadyExists;
        }
        catch (UnauthorizedAccessException)
        {
            return Error.FileNoPermission;
        }
        catch (IOException)
        {
            return Error.FileCantRead;
        }
    }

    internal static EncodedClassSave Encode(ClassData classDetails, long playtimeMs, ClassSaveTrailer trailer)
    {
        EncodedClassSave snapshot = ClassSaveFile.Encode(classDetails, playtimeMs, trailer);

        foreach ((int seat, RosterMember member) in classDetails.Roster)
        {
            snapshot.NativeState.Members[seat] = snapshot.NativeState.Members[seat] with { CharacterId = member.CharacterId };
        }

        return snapshot;
    }

    internal static Error Write(string id, byte[] snapshot, bool overwrite)
    {
        if (!ValidName(id) || snapshot.Length > MaxSaveBytes)
            return Error.InvalidData;

        string path = SavePath(id);
        var pending = $"{path}.{Guid.NewGuid():N}.tmp";

        try
        {
            Assets.Files.CreateDirectory(Folder);
            Assets.Files.WriteNewFile(pending, snapshot);
            Assets.Files.MoveFile(pending, path, overwrite);

            return Error.Ok;
        }
        catch (UnauthorizedAccessException)
        {
            return Error.FileNoPermission;
        }
        catch (IOException) when (!overwrite && Assets.Files.FileExists(path))
        {
            return Error.AlreadyExists;
        }
        catch (IOException)
        {
            return Error.FileCantWrite;
        }
        finally
        {
            Assets.Files.TryDeleteFile(pending);
        }
    }

    internal static Error Erase(string id)
    {
        if (!ValidName(id))
            return Error.FileNotFound;

        try
        {
            string path = SavePath(id);

            if (ReadPath(path, id) is null)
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

    private static ClassSave? ReadPath(string path, string id)
    {
        try
        {
            if (!Assets.Files.FileExists(path) || Assets.Files.IsLink(path))
                return null;

            using FileStream stream = Assets.Files.OpenRead(path);

            if (stream.Length > MaxSaveBytes)
                return null;

            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            long savedAt = new DateTimeOffset(Assets.Files.ModifiedUtc(path)).ToUnixTimeSeconds();

            return ClassSaveFile.Read(bytes, id, savedAt);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return null;
        }
    }

    private static string SavePath(string id)
    {
        string name = id + Extension;
        string? exact = null;
        string? fallback = null;

        foreach (string path in Assets.Files.TryVisibleFilesIn(Folder) ?? [])
        {
            string filename = Path.GetFileName(path);

            if (filename == name)
                exact = filename;
            else if (filename.Equals(name, StringComparison.OrdinalIgnoreCase) && (fallback is null || string.CompareOrdinal(filename, fallback) < 0))
                fallback = filename;
        }

        return Path.Combine(Folder, exact ?? fallback ?? name);
    }

    private static bool IsUnlinkedSave(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && !Assets.Files.IsLink(path);
}