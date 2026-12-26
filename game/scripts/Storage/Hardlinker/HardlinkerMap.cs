using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;
using AAReborn.Storage.Installation;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Storage.Hardlinker;

internal static class HardlinkerMap
{
    internal const string TextureFolder = "harderlinker";
    internal const string CacheFolder = "hardlinker";
    private const string SourcePrefix = TextureFolder + "/";
    internal const string FileName = "pathmap.json";
    private const string BundlePath = "res://game/scripts/Storage/Hardlinker/" + FileName;
    private static readonly SearchValues<char> FolderCharacters = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-");
    private static readonly Lazy<Dictionary<string, string>?> Bundled = new(ReadBundle);

    internal static Dictionary<string, string>? Load(IInstallationFiles files)
    {
        try
        {
            string path = Path.Combine(files.GetRebornDirectory(), CacheFolder, FileName);

            if (files.FileExists(path))
            {
                using FileStream stream = files.OpenRead(path);
                using var document = JsonDocument.Parse(stream);

                return ReadMappings(document.RootElement);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            // A failed update must not prevent offline play.
        }

        return Bundled.Value;
    }

    private static Dictionary<string, string>? ReadBundle()
    {
        if (!FileAccess.FileExists(BundlePath))
            return null;

        try
        {
            using var document = JsonDocument.Parse(FileAccess.GetFileAsBytes(BundlePath));

            return ReadMappings(document.RootElement);
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            return null;
        }
    }

    internal static void Validate(ReadOnlyMemory<byte> mapping)
    {
        using var document = JsonDocument.Parse(mapping);
        ReadMappings(document.RootElement, validateOnly: true);
    }

    private static Dictionary<string, string>? ReadMappings(JsonElement rows, bool validateOnly = false)
    {
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0)
            throw new InvalidDataException("Empty Hardlinker mapping.");

        Dictionary<string, string>? paths = validateOnly ? null : new(rows.GetArrayLength(), StringComparer.Ordinal);
        Dictionary<string, string>? folders = validateOnly ? null : new(StringComparer.Ordinal);

        foreach (JsonElement row in rows.EnumerateArray())
        {
            string slot = Field(row, "target");
            string source = Field(row, "source");
            int prefix = slot.StartsWith("skirt", StringComparison.Ordinal) ? 5 : slot.StartsWith("sitagi", StringComparison.Ordinal) ? 6 : 0;

            if (prefix == 0 || slot.Length <= prefix || slot.AsSpan(prefix).ContainsAnyExceptInRange('0', '9') || !source.StartsWith(SourcePrefix, StringComparison.Ordinal) || !IsFolder(source.AsSpan(SourcePrefix.Length)))
                throw new InvalidDataException("Invalid Hardlinker mapping.");

            if (validateOnly)
                continue;

            ref string? folder = ref CollectionsMarshal.GetValueRefOrAddDefault(folders!, source, out _);
            folder ??= source[SourcePrefix.Length..];

            // The updater recreates each target in order, including duplicate slots 86 and 529.
            paths![slot] = folder;
        }

        return paths;
    }

    internal static bool IsFolder(ReadOnlySpan<char> folder)
    {
        return !folder.IsEmpty && !folder.ContainsAnyExcept(FolderCharacters);
    }

    internal static string Field(JsonElement row, string key)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(key, out JsonElement field) || field.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Invalid Hardlinker metadata.");

        try
        {
            return field.GetString()!;
        }
        catch (InvalidOperationException error)
        {
            throw new InvalidDataException("Invalid Hardlinker metadata.", error);
        }
    }
}