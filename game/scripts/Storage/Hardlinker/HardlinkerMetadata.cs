using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;

namespace AAReborn.Storage.Hardlinker;

internal static class HardlinkerMetadata
{
    private static readonly SearchValues<char> FolderCharacters = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-");
    private static readonly SearchValues<char> FileCharacters = SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_ ().-");
    private static readonly SearchValues<char> HexCharacters = SearchValues.Create("0123456789abcdefABCDEF");

    internal static Texture ParseTexture(JsonElement row, string root)
    {
        string relative = Field(row, "path");
        int slash = relative.IndexOf('/');

        if (slash < 1 || relative.Length <= slash + ".png".Length + 1 || !IsFolder(relative.AsSpan(0, slash)) || !relative.EndsWith(".png", StringComparison.Ordinal) || relative.AsSpan(slash + 1).ContainsAnyExcept(FileCharacters))
            throw new InvalidDataException("Invalid Hardlinker texture path.");

        string hash = Field(row, "md5");
        long size = row.GetProperty("size").GetInt64();

        if (size <= 0 || hash.Length != MD5.HashSizeInBytes * 2 || hash.AsSpan().ContainsAnyExcept(HexCharacters))
            throw new InvalidDataException("Invalid texture metadata.");

        return new Texture(relative, Path.Join(root, relative.AsSpan(0, slash), relative.AsSpan(slash + 1)), size, hash);
    }

    internal static bool IsFolder(ReadOnlySpan<char> folder) => !folder.IsEmpty && !folder.ContainsAnyExcept(FolderCharacters);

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

    internal readonly record struct Texture(string Relative, string Path, long Size, string Hash);
}