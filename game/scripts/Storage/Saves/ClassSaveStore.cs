using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using File = System.IO.File;
using GodotFile = Godot.FileAccess;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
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

    internal static EncodedClassSave Encode(ClassData classDetails, long playtimeMs, ClassSaveResume? resume, JsonObject? moduleStorageSnapshot)
    {
        moduleStorageSnapshot ??= new JsonObject();
        foreach (var (seat, member) in classDetails.Roster)
        {
            string key = RosterCard.AauStorageKey(member, seat);
            if (member.AauStyleIndex == 0)
                continue;

            if (moduleStorageSnapshot[key] is not JsonObject card)
            {
                card = new JsonObject();
                moduleStorageSnapshot[key] = card;
            }

            if (!card.ContainsKey(AauStorageFormat.StyleKey))
                card[AauStorageFormat.StyleKey] = (double)member.AauStyleIndex;
        }

        var snapshot = ClassSaveFile.Encode(classDetails, playtimeMs, resume, moduleStorageSnapshot);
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

    internal static ClassSave RestoreStyles(ClassSave save)
    {
        if (save.ModuleStorage is not { } storage)
            return save;

        var members = save.SavedClass.Roster;
        Dictionary<int, RosterMember>? restored = null;
        foreach (var (seat, member) in members)
        {
            string key = RosterCard.AauStorageKey(member, seat);
            if (AauStorageFormat.ReadStyle(storage, key) is not { } style || style == member.AauStyleIndex)
                continue;

            restored ??= new(members);
            restored[seat] = member with
            {
                AauStyleIndex = style
            };
        }

        if (restored is null)
            return save;

        return save with
        {
            SavedClass = save.SavedClass with
            {
                Roster = restored
            }
        };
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
            var storage = save.Owner == ClassSaveOwner.Original ? ReadAauSidecar(path) : save.ModuleStorage;

            return RestoreStyles(save with
            {
                ModuleStorage = storage
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return null;
        }
    }

    private static JsonObject? ReadAauSidecar(string path)
    {
        try
        {
            var file = new FileInfo(Path.ChangeExtension(path, ".json"));
            if (!file.Exists || file.Length > MaxSaveBytes || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                return null;

            return AauStorageFormat.ReadSidecar(File.ReadAllBytes(file.FullName));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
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
