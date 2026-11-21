using System.Text;
using System.Text.Json;
using Godot;
using File = System.IO.File;
using GodotFile = Godot.FileAccess;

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

        string path = SavePath(id);
        var save = ReadPath(path, id);
        if (save is { Resume: null, SavedClass.Roster.Count: > 0 } && AauSavePeriods.Read(Assets.DataDirectory, Path.GetFileName(path)) is { } period)
            return save with
            {
                Resume = new(period)
            };

        return save;
    }

    internal static bool Exists(string id)
    {
        return File.Exists(SavePath(id));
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

            return ReadAauStyles(ClassSaveFile.Read(bytes, id, savedAt), path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return null;
        }
    }

    private static ClassSave ReadAauStyles(ClassSave save, string path)
    {
        try
        {
            var file = new FileInfo(Path.ChangeExtension(path, ".json"));
            if (!file.Exists || file.Length > MaxSaveBytes || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                return save;

            // AA2U uses the original encoded name bytes in its character keys.
            using var document = JsonDocument.Parse(File.ReadAllText(file.FullName, Encoding.Latin1));
            if (document.RootElement is not { ValueKind: JsonValueKind.Object } root)
                return save;

            var roster = new Dictionary<int, RosterMember>(save.SavedClass.Roster);
            foreach (var (seat, member) in save.SavedClass.Roster)
            {
                string key = RosterCard.AauStorageKey(member, seat);
                if (root.TryGetProperty(key, out var stored) && stored.ValueKind == JsonValueKind.Object &&
                    stored.TryGetProperty("m_currCardStyle", out var style) && style.ValueKind == JsonValueKind.Number &&
                    style.TryGetInt32(out int index) && index > 0)
                {
                    roster[seat] = member with
                    {
                        AauStyleIndex = index
                    };
                }
            }

            return save with
            {
                SavedClass = save.SavedClass with
                {
                    Roster = roster
                }
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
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
