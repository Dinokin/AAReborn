internal static class CharacterTextureFormat
{
    private static readonly byte[] PngSignature = Convert.FromHexString("89504E470D0A1A0A");

    internal static string Extension(string name, ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(PngSignature))
        {
            return ".png";
        }

        if (bytes.StartsWith("DDS "u8))
        {
            return ".dds";
        }

        if (bytes.StartsWith("BM"u8))
        {
            return ".bmp";
        }

        return Path.GetExtension(name).ToLowerInvariant();
    }
}
