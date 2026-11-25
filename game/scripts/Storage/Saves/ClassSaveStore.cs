using System.Text.Json;
using Godot;
using File = System.IO.File;
using GodotFile = Godot.FileAccess;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Class;

namespace AAReborn.Storage.Saves;

internal static class ClassSaveStore
{
    private const int MaxSaveBytes = 256 * 1024 * 1024;
    private const string Extension = ".sav";
    private static string Folder => Path.Combine(Assets.DataDirectory, "save", "class");

    internal static bool HasSaves()
    {
        if (!DirAccess.DirExistsAbsolute(Folder))
            return GodotFile.FileExists(Folder);

        using var folder = DirAccess.Open(Folder);

        return folder is null || folder.GetFiles().Any(file => IsSaveFile(file) && !folder.IsLink(file));
    }

    internal static ClassCatalog Catalog()
    {
        if (!DirAccess.DirExistsAbsolute(Folder))
            return new([], GodotFile.FileExists(Folder) ? 1 : 0);

        using var folder = DirAccess.Open(Folder);
        if (folder is null)
            return new([], 1);

        var records = new List<ClassSave>();
        int unreadable = 0;
        foreach (string file in folder.GetFiles())
        {
            if (!IsSaveFile(file) || folder.IsLink(file))
                continue;

            string path = Path.Combine(Folder, file);
            if (ReadPath(path, file.GetBaseName()) is { } record)
                records.Add(record);
            else
                unreadable++;
        }

        return new(records, unreadable);
    }

    internal static ClassSave? Read(string id)
    {
        if (!ValidName(id))
            return null;

        return ReadPath(SavePath(id), id);
    }

    internal static Error Preflight(string id, bool overwrite)
    {
        if (!ValidName(id))
            return Error.InvalidData;

        string path = SavePath(id);
        if (!File.Exists(path))
            return Error.Ok;

        if (ReadPath(path, id) is null)
            return Error.FileCorrupt;

        return overwrite ? Error.Ok : Error.AlreadyExists;
    }

    internal static EncodedClassSave Encode(ClassData classDetails, long playtimeMs, ClassSaveResume? resume)
    {
        var snapshot = ClassSaveFile.Encode(classDetails, playtimeMs, resume);
        foreach (var (seat, member) in classDetails.Roster)
            snapshot.NativeState.Members[seat] = snapshot.NativeState.Members[seat] with
            {
                Member = member
            };

        return snapshot;
    }

    internal static Error Write(string id, byte[] snapshot, bool overwrite)
    {
        if (!ValidName(id) || snapshot.Length > MaxSaveBytes)
            return Error.InvalidData;

        string path = SavePath(id);
        string pending = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(pending, snapshot);
            File.Move(pending, path, overwrite);

            return Error.Ok;
        }
        catch (UnauthorizedAccessException)
        {
            return Error.FileNoPermission;
        }
        catch (IOException)
        {
            return !overwrite && File.Exists(path) ? Error.AlreadyExists : Error.FileCantWrite;
        }
        finally
        {
            if (File.Exists(pending))
                DirAccess.RemoveAbsolute(pending);
        }
    }

    internal static Error Erase(string id)
    {
        return Read(id) is null ? Error.FileNotFound : DirAccess.RemoveAbsolute(SavePath(id));
    }

    internal static bool ValidName(string id)
    {
        return id.Length > 0 && id is not ("." or "..") && id.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0 &&
            id.All(character => !char.IsControl(character));
    }

    private static ClassSave? ReadPath(string path, string id)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxSaveBytes || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                return null;

            byte[] bytes = File.ReadAllBytes(path);
            long savedAt = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeSeconds();

            var save = ClassSaveFile.Read(bytes, id, savedAt);
            return save.Owner == ClassSaveOwner.Original ? RestoreSidecarStyles(path, save) : save;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return null;
        }
    }

    private static ClassSave RestoreSidecarStyles(string path, ClassSave save)
    {
        try
        {
            var file = new FileInfo(Path.ChangeExtension(path, ".json"));
            if (!file.Exists || file.Length > MaxSaveBytes || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                return save;

            var roster = AauStorageFormat.ReadSidecar(File.ReadAllBytes(file.FullName), save.SavedClass.Roster);

            return ReferenceEquals(roster, save.SavedClass.Roster) ? save : save with
            {
                SavedClass = save.SavedClass with
                {
                    Roster = roster
                }
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return save;
        }
    }

    private static string SavePath(string id)
    {
        using var folder = DirAccess.Open(Folder);
        string name = id + Extension;
        var files = folder?.GetFiles();
        string? existing = files?.FirstOrDefault(file => file.Equals(name, StringComparison.Ordinal))
            ?? files?.FirstOrDefault(file => file.Equals(name, StringComparison.OrdinalIgnoreCase));

        return Path.Combine(Folder, existing ?? name);
    }

    private static bool IsSaveFile(string file)
    {
        return file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    }
}
