using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Formats.Original.Textures;

internal static class CharacterTextureFormat
{
    private static readonly byte[] PngSignature = Convert.FromHexString("89504E470D0A1A0A");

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

        return Path.GetExtension(name).ToLowerInvariant();
    }

    internal static Error Load(Image image, string extension, byte[] imageBytes, bool normalizeDds = false)
    {
        return extension switch
        {
            ".bmp" => CharacterBitmap.Load(image, imageBytes),
            ".tga" => image.LoadTgaFromBuffer(imageBytes),
            ".png" => image.LoadPngFromBuffer(imageBytes),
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
