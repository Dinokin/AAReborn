using AAReborn.Formats.Original.Textures;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Storage;

internal static class PhotoFiles
{
    // Godot appends unmatched extensions to the entire document URI.
    internal static string[] SaveFilters => OperatingSystem.IsAndroid() ? ["* ; PNG image ; image/png"] : ["*.png ; PNG image ; image/png"];

    internal static Image ReadImage(string path)
    {
        // TGA has no required signature. For opaque Android document URIs, the other five formats identify themselves.
        string name = path.StartsWith("content://", StringComparison.Ordinal) ? "image.tga" : path;

        return CharacterTextureFormat.DecodeImage(name, FileAccess.GetFileAsBytes(path), true) ?? throw new InvalidDataException("Could not read the selected PNG, JPEG, WebP, BMP, TGA, or DDS image.");
    }

    internal static void SavePng(string path, byte[] png)
    {
        if (!path.StartsWith("content://", StringComparison.Ordinal) && !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            path += ".png";

        using FileAccess file = FileAccess.Open(path, FileAccess.ModeFlags.Write) ?? throw new IOException($"Could not export PNG ({FileAccess.GetOpenError()}).");

        if (!file.StoreBuffer(png))
            throw new IOException($"Could not export PNG ({file.GetError()}).");
    }
}