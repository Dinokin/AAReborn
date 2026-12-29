using System.Buffers.Binary;
using AAReborn.Formats.Images;
using Godot;

namespace AAReborn.Formats.Original.Textures;

internal static class TextureFormat
{
    private static readonly string[] SupportedExtensions =
    [
        ".bmp",
        ".png",
        ".tga",
        ".dds",
        ".jpg",
        ".jpeg",
        ".webp"
    ];

    internal static ReadOnlySpan<string> Extensions => SupportedExtensions;

    internal static bool IsSupported(string path) => ExtensionPriority(Path.GetExtension(path.AsSpan())) < Extensions.Length;

    internal static int ExtensionPriority(ReadOnlySpan<char> extension)
    {
        for (var index = 0; index < Extensions.Length; index++)
        {
            if (extension.Equals(Extensions[index], StringComparison.OrdinalIgnoreCase))
                return index;
        }

        return Extensions.Length;
    }

    internal static string Extension(string name, ReadOnlySpan<byte> imageBytes) => SignatureExtension(imageBytes) ?? Path.GetExtension(name).ToLowerInvariant();

    private static string? SignatureExtension(ReadOnlySpan<byte> imageBytes)
    {
        if (imageBytes.StartsWith(PngFormat.Signature))
            return ".png";

        if (imageBytes.StartsWith("DDS "u8))
            return ".dds";

        if (imageBytes.StartsWith("BM"u8))
            return ".bmp";

        if (imageBytes is [0xff, 0xd8, 0xff, ..])
            return ".jpg";

        if (imageBytes.StartsWith("RIFF"u8) && imageBytes.Length >= 12 && imageBytes.Slice(8, 4).SequenceEqual("WEBP"u8))
            return ".webp";

        return null;
    }

    internal static Vector2I? TgaSize(string name, ReadOnlySpan<byte> bytes)
    {
        const int headerBytes = 18;
        const int widthOffset = 12;
        const int heightOffset = 14;

        if (bytes.Length < headerBytes || !name.EndsWith(".tga", StringComparison.OrdinalIgnoreCase) || SignatureExtension(bytes) is not null)
            return null;

        return new Vector2I(BinaryPrimitives.ReadUInt16LittleEndian(bytes[widthOffset..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[heightOffset..]));
    }

    internal static Error Load(Image image, string extension, byte[] imageBytes, bool normalizeDds = false)
    {
        return extension switch
        {
            ".bmp" => BitmapFormat.Load(image, imageBytes),
            ".tga" => image.LoadTgaFromBuffer(imageBytes),
            ".png" => image.LoadPngFromBuffer(imageBytes),
            ".jpg" or ".jpeg" => image.LoadJpgFromBuffer(imageBytes),
            ".webp" => image.LoadWebpFromBuffer(imageBytes),
            ".dds" => normalizeDds ? DdsFormat.Load(image, imageBytes) : image.LoadDdsFromBuffer(imageBytes),
            _ => Error.FileUnrecognized
        };
    }

    internal static Image? DecodeImage(string name, byte[] textureBytes, bool normalizeDds = false)
    {
        string extension = Extension(name, textureBytes);

        if (extension == ".bmp")
            textureBytes = BitmapFormat.RestoreSignature(textureBytes);

        var image = new Image();
        Error decodeResult = Load(image, extension, textureBytes, normalizeDds);

        if (decodeResult == Error.Ok)
            return image;

        image.Dispose();

        return null;
    }
}