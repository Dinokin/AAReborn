using System.Text.Json;
using Godot;
using File = System.IO.File;
using GodotFile = Godot.FileAccess;

internal static class ClassSaveStore
{
    // JSON expands the cards to base64 and also stores structured class progress.
    private const int MaxSaveBytes = 256 * 1024 * 1024;
    private const int DocumentPrefixBytes = 64;
    private const string Extension = ".json";
    private static string Folder => Path.Combine(Assets.DataDirectory, "save", "class");

    internal static bool HasSaves()
    {
        if (!DirAccess.DirExistsAbsolute(Folder))
            return GodotFile.FileExists(Folder);

        using var folder = DirAccess.Open(Folder);

        return folder is null || folder.GetFiles().Any(file => IsSaveFile(file) && !folder.IsLink(file) && !IsAauSidecarPath(Path.Combine(Folder, file)));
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
            {
                records.Add(record);
            }
            else if (!IsAauSidecarPath(path))
            {
                unreadable++;
            }
        }

        return new(records, unreadable);
    }

    internal static ClassSave? Read(string id)
    {
        return ValidName(id) ? ReadPath(SavePath(id), id) : null;
    }

    internal static bool Exists(string id)
    {
        return File.Exists(SavePath(id));
    }

    internal static bool IsAauSidecar(string id)
    {
        return IsAauSidecarPath(SavePath(id));
    }

    internal static Error Write(string id, byte[] snapshot)
    {
        if (!ValidName(id) || snapshot.Length > MaxSaveBytes)
            return Error.InvalidData;

        string path = SavePath(id);
        string pending = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(pending, snapshot);
            File.Move(pending, path, overwrite: true);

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

            return ClassJsonSaveFormat.Read(bytes, id, savedAt);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidDataException)
        {
            return null;
        }
    }

    private static bool IsAauSidecarPath(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxSaveBytes || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;

            using var stream = file.OpenRead();
            Span<byte> prefix = stackalloc byte[DocumentPrefixBytes];
            int prefixLength = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
            ReadOnlySpan<byte> header = prefix[..prefixLength];
            if (header.StartsWith("\uFEFF"u8))
                header = header["\uFEFF"u8.Length..];

            var reader = new Utf8JsonReader(header, isFinalBlock: false, state: default);
            // The game's own saves put version first, so the menu can recognize them without reading the cards.
            if (reader.Read() && reader.TokenType == JsonTokenType.StartObject && reader.Read() && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("version"u8))
                return false;

            stream.Position = 0;
            using var document = JsonDocument.Parse(stream);
            return document.RootElement is { ValueKind: JsonValueKind.Object } root &&
                root.TryGetProperty("class_name", out var name) && name.ValueKind == JsonValueKind.String &&
                !root.TryGetProperty("version", out _) && !root.TryGetProperty("class", out _);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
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
