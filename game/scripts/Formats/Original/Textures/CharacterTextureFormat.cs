using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Formats.Original.Textures;

internal static class CharacterTextureFormat
{
    private static readonly byte[] PngSignature = Convert.FromHexString("89504E470D0A1A0A");

    private static readonly string[] SupportedExtensions = [".bmp", ".png", ".tga", ".dds", ".jpg", ".jpeg", ".webp"];
    internal static ReadOnlySpan<string> Extensions => SupportedExtensions;

    internal static bool IsSupported(string path)
    {
        return ExtensionPriority(Path.GetExtension(path.AsSpan())) < Extensions.Length;
    }

    internal static int ExtensionPriority(ReadOnlySpan<char> extension)
    {
        for (int index = 0; index < Extensions.Length; index++)
            if (extension.Equals(Extensions[index], StringComparison.OrdinalIgnoreCase))
                return index;

        return Extensions.Length;
    }

    internal static string Extension(string name, ReadOnlySpan<byte> imageBytes)
    {
        if (imageBytes.StartsWith(PngSignature))
        {
            return ".png";
        }

        if (imageBytes.StartsWith("DDS "u8))
        {
            return ".dds";
        }

        if (imageBytes.StartsWith("BM"u8))
        {
            return ".bmp";
        }

        if (imageBytes is [0xff, 0xd8, 0xff, ..])
            return ".jpg";
        if (imageBytes.StartsWith("RIFF"u8) && imageBytes.Length >= 12 && imageBytes.Slice(8, 4).SequenceEqual("WEBP"u8))
            return ".webp";

        return Path.GetExtension(name).ToLowerInvariant();
    }

    internal static Error Load(Image image, string extension, byte[] imageBytes, bool normalizeDds = false)
    {
        return extension switch
        {
            ".bmp" => CharacterBitmap.Load(image, imageBytes),
            ".tga" => image.LoadTgaFromBuffer(imageBytes),
            ".png" => image.LoadPngFromBuffer(imageBytes),
            ".jpg" or ".jpeg" => image.LoadJpgFromBuffer(imageBytes),
            ".webp" => image.LoadWebpFromBuffer(imageBytes),
            ".dds" => normalizeDds ? CharacterDds.Load(image, imageBytes) : image.LoadDdsFromBuffer(imageBytes),
            _ => Error.FileUnrecognized
        };
    }

    internal static Image? DecodeImage(AssetFile file)
    {
        return DecodeImage(file.Name, file.Bytes, normalizeDds: true);
    }

    internal static Image? DecodeImage(string name, byte[] textureBytes, bool normalizeDds = false)
    {
        string extension = Extension(name, textureBytes);
        if (extension == ".bmp")
            textureBytes = CharacterBitmap.RestoreSignature(textureBytes);

        var image = new Image();
        Error decodeResult = Load(image, extension, textureBytes, normalizeDds);
        if (decodeResult == Error.Ok)
            return image;

        image.Dispose();

        return null;
    }

}
