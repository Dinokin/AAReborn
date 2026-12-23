using System.Text.Json;
using AAReborn.Storage.Installation;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Storage.Hardlinker;

internal static class HardlinkerMap
{
    internal const int MaxMapBytes = 1024 * 1024;
    private static readonly Lazy<Dictionary<string, string>> Bundled = new(ReadBundle);

    internal static string CachePath(IInstallationFiles files) => Path.Combine(files.GetRebornDirectory(), "harderlinker", "pathmap.json");

    internal static Dictionary<string, string> Load(IInstallationFiles files)
    {
        try
        {
            string path = CachePath(files);

            if (files.FileExists(path))
            {
                using FileStream stream = files.OpenRead(path);

                if (stream.Length <= MaxMapBytes)
                    return Parse(stream);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            // A failed update must not prevent offline play.
        }

        return Bundled.Value;
    }

    private static Dictionary<string, string> ReadBundle()
    {
        using var stream = new MemoryStream(FileAccess.GetFileAsBytes("res://game/scripts/Storage/Hardlinker/pathmap.json"), false);

        return Parse(stream);
    }

    internal static Dictionary<string, string> Parse(Stream stream)
    {
        using var document = JsonDocument.Parse(stream);
        JsonElement rows = document.RootElement;

        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0)
            throw new InvalidDataException("Empty Hardlinker mapping.");

        Dictionary<string, string> paths = new(rows.GetArrayLength(), StringComparer.OrdinalIgnoreCase);

        foreach (JsonElement row in rows.EnumerateArray())
        {
            string slot = Field(row, "target");
            string source = Field(row, "source");
            int prefix = slot.StartsWith("skirt", StringComparison.Ordinal) ? 5 : slot.StartsWith("sitagi", StringComparison.Ordinal) ? 6 : 0;

            if (prefix == 0 || slot.Length <= prefix || slot.AsSpan(prefix).ContainsAnyExceptInRange('0', '9') || !source.StartsWith("harderlinker/", StringComparison.Ordinal) || !IsFolder(source.AsSpan("harderlinker/".Length)))
                throw new InvalidDataException("Invalid Hardlinker mapping.");

            // The updater recreates each target in order, including duplicate slots 86 and 529.
            paths[slot] = "texture/" + source;
        }

        return paths;
    }

    internal static bool IsFolder(ReadOnlySpan<char> folder) => !folder.IsEmpty && !folder.ContainsAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-");

    internal static string Field(JsonElement row, string key)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(key, out JsonElement field) || field.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Invalid Hardlinker metadata.");

        return field.GetString()!;
    }
}