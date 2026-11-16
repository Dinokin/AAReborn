using System.Text.Json;
using System.Buffers.Binary;

internal static class CreatorCardFile
{
    internal readonly record struct CardRead(CreatorDocument Document, bool Original);

    internal const string Extension = ".png";
    private const int CurrentVersion = 1;
    private const int MaximumBytes = 64 * 1024 * 1024;
    private const int MaximumPreviewBytes = 16 * 1024 * 1024;
    private const int MaximumPreviewDimension = 4096;
    private const int MaximumNameCharacters = 64;
    private const int MaximumDescriptionCharacters = 4096;
    private const int MaximumCardNumber = 9999;
    private const int PngSignatureBytes = 8;
    private const int PngWordBytes = sizeof(uint);
    private const int PngChunkHeaderBytes = PngWordBytes * 2;
    private const int PngChunkOverheadBytes = PngWordBytes * 3;
    private const int PngWidthOffset = 16;
    private const int PngHeightOffset = 20;
    private const int MinimumPngHeaderBytes = 24;
    private const uint CrcPolynomial = 0xedb88320u;
    private const int BitsPerByte = 8;

    internal static CreatorDocument Read(string path)
    {
        return ReadCard(path).Document;
    }

    internal static CardRead ReadCard(string path)
    {
        if (new FileInfo(path).Length > MaximumBytes)
        {
            throw new InvalidDataException("Character card is too large.");
        }

        byte[] bytes = File.ReadAllBytes(path);
        byte[]? payload = ReadPayload(bytes);
        if (payload is null)
        {
            string filename = Path.GetFileName(path);
            var document = CreatorDocument.Import(bytes, filename);

            return new(document, true);
        }

        try
        {
            var document = JsonSerializer.Deserialize<CreatorDocument>(payload!) ?? throw new InvalidDataException("Empty character card.");
            if (document.Format != "AAReborn.Character" || document.Version != CurrentVersion)
            {
                throw new InvalidDataException("Unsupported character card version.");
            }

            if (document.Values is null || document.ImportedCard is null || document.Cover is null ||
                document.Portrait is null || document.Wardrobe is null || document.Family is null || document.Given is null ||
                document.Description is null || document.EmbeddedAssets is null || !Guid.TryParseExact(document.Id, "N", out _) ||
                document.Family.EnumerateRunes().Count() > MaximumNameCharacters || document.Given.EnumerateRunes().Count() > MaximumNameCharacters || document.Description.Length > MaximumDescriptionCharacters ||
                document.Family.Contains('\n') || document.Family.Contains('\r') || document.Given.Contains('\n') || document.Given.Contains('\r'))
            {
                throw new InvalidDataException("Invalid character card fields.");
            }

            ValidatePreview(document.Cover);
            ValidatePreview(document.Portrait);
            CharacterMeshVisibility.Validate(document.Appearance);
            CharacterCardAssets.Validate(document.Appearance, document.EmbeddedAssets);
            document.EmbedCharacterAssets |= document.EmbeddedAssets.Length > 0 || CharacterCardAssets.HasEmbeddedAssets(document.ImportedCard);
            global::CreatorDocument receiverDocument = document;
            string computedFilename = Path.GetFileName(path);
            receiverDocument.ToMember(computedFilename);

            return new(document, false);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("Invalid character card.", e);
        }
    }

    internal static string Save(CreatorDocument document, string directory, string? overwrite = null)
    {
        if (document.Format != "AAReborn.Character" || document.Version != CurrentVersion || !Guid.TryParseExact(document.Id, "N", out _))
        {
            throw new InvalidDataException("Invalid character document identity.");
        }

        document.ToMember();
        Directory.CreateDirectory(directory);
        string path;
        if (overwrite is null)
        {
            path = NewCardPath(directory, document.Gender);
        }
        else
        {
            path = overwrite;
        }

        if (!Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Cards must be saved in the character directory.");
        }

        string parentDirectory = Path.GetDirectoryName(path)!;
        string fullParentDirectory = Path.GetFullPath(parentDirectory);
        string fullDirectory = Path.GetFullPath(directory);
        if (!fullParentDirectory.Equals(fullDirectory, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Cards must be saved in the character directory.");
        }

        if (overwrite is null && File.Exists(path))
        {
            throw new IOException("A card with this identifier already exists. Use Save as New.");
        }

        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Cannot overwrite a linked character card.");
        }

        if (overwrite is not null && File.Exists(path))
        {
            var card = ReadCard(path);
            if (card.Original)
            {
                throw new IOException("Original cards are import-only. Save this character as a new card.");
            }
        }
        var storedDocument = CharacterCardAssets.PrepareCard(document, Assets.DataDirectory);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(storedDocument);
        ValidatePreview(document.Cover);
        if (document.Cover.Length == 0)
        {
            throw new InvalidDataException("A card preview image is required before saving.");
        }

        byte[] bytes = Embed(storedDocument.Cover, payload);
        if (bytes.Length > MaximumBytes)
        {
            throw new InvalidDataException("Character card is too large.");
        }

        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite is not null);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        return path;
    }

    private static string NewCardPath(string directory, int gender)
    {
        string genderCode = gender == 0 ? "m" : "f";
        var filenames = Directory.EnumerateFiles(directory).Select(
            path => Path.GetFileName(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int number = 1; number <= MaximumCardNumber; number++)
        {
            FormattableString filename = $"aar_{genderCode}_{number:D4}{Extension}";
            string name = FormattableString.Invariant(filename);
            if (!filenames.Contains(name))
            {
                return Path.Combine(directory, name);
            }
        }

        throw new IOException("All four-digit character card filenames are already in use.");
    }

    // arCd: ancillary, private, reserved-bit valid, safe-to-copy PNG chunk.
    // Standard viewers ignore it and display the normal IDAT image.
    private static byte[]? ReadPayload(byte[] png)
    {
        int end = RosterCard.PreviewLength(png);
        byte[]? result = null;
        for (int offset = PngSignatureBytes; offset < end;)
        {
            var header = png.AsSpan(offset);
            int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(header));
            int chunkOffset = offset + PngWordBytes;
            int chunkLength = length + PngWordBytes;
            var chunk = png.AsSpan(chunkOffset, chunkLength);
            if (chunk[..PngWordBytes].SequenceEqual("arCd"u8))
            {
                if (result is not null)
                {
                    throw new InvalidDataException("Duplicate character data chunks.");
                }

                int crcOffset = offset + PngChunkHeaderBytes + length;
                var crcBytes = png.AsSpan(crcOffset);
                uint crc = BinaryPrimitives.ReadUInt32BigEndian(crcBytes);
                if (Checksum(chunk) != crc)
                {
                    throw new InvalidDataException("Character card data checksum failed.");
                }

                result = chunk[PngWordBytes..].ToArray();
            }
            offset += length + PngChunkOverheadBytes;
        }

        return result;
    }

    internal static byte[] Embed(byte[] preview, byte[] payload)
    {
        ValidatePreview(preview);
        if (preview.Length == 0 || preview.Length + (long)payload.Length + PngChunkOverheadBytes > MaximumBytes)
        {
            throw new InvalidDataException("Invalid card image or character data size.");
        }

        using var stream = new MemoryStream();
        // Copy the preview's chunks, dropping any prior AAReborn payload.
        var signature = preview.AsSpan(0, PngSignatureBytes);
        stream.Write(signature);
        for (int offset = PngSignatureBytes; offset < preview.Length - PngChunkOverheadBytes;)
        {
            var header = preview.AsSpan(offset);
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(header);
            int typeOffset = offset + PngWordBytes;
            var type = preview.AsSpan(typeOffset, PngWordBytes);
            if (!type.SequenceEqual("arCd"u8) && !type.SequenceEqual("arAp"u8))
            {
                int chunkLength = length + PngChunkOverheadBytes;
                var chunkBytes = preview.AsSpan(offset, chunkLength);
                stream.Write(chunkBytes);
            }

            offset += length + PngChunkOverheadBytes;
        }
        Span<byte> word = stackalloc byte[PngWordBytes];
        uint payloadLength = (uint)payload.Length;
        BinaryPrimitives.WriteUInt32BigEndian(word, payloadLength);
        stream.Write(word);
        byte[] chunk = new byte[payload.Length + PngWordBytes];
        "arCd"u8.CopyTo(chunk);
        payload.CopyTo(chunk, PngWordBytes);
        stream.Write(chunk);
        uint checksum = Checksum(chunk);
        BinaryPrimitives.WriteUInt32BigEndian(word, checksum);
        stream.Write(word);
        int endOffset = preview.Length - PngChunkOverheadBytes;
        var endChunk = preview.AsSpan(endOffset);
        stream.Write(endChunk);

        return stream.ToArray();
    }

    internal static byte[] CleanPreview(byte[] preview)
    {
        ValidatePreview(preview);
        if (preview.Length == 0)
        {
            return preview;
        }
        using var stream = new MemoryStream();
        var signature = preview.AsSpan(0, PngSignatureBytes);
        stream.Write(signature);
        for (int offset = PngSignatureBytes; offset < preview.Length;)
        {
            var header = preview.AsSpan(offset);
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(header);
            int typeOffset = offset + PngWordBytes;
            var type = preview.AsSpan(typeOffset, PngWordBytes);
            int chunkLength = length + PngChunkOverheadBytes;
            if (!type.SequenceEqual("arCd"u8) && !type.SequenceEqual("arAp"u8))
            {
                var chunk = preview.AsSpan(offset, chunkLength);
                stream.Write(chunk);
            }
            offset += chunkLength;
        }

        return stream.ToArray();
    }

    private static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < BitsPerByte; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : CrcPolynomial);
            }
        }

        return ~crc;
    }

    private static void ValidatePreview(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return;
        }

        if (bytes.Length > MaximumPreviewBytes || RosterCard.PreviewLength(bytes) != bytes.Length || bytes.Length < MinimumPngHeaderBytes)
        {
            throw new InvalidDataException("Invalid character preview image.");
        }

        var widthBytes = bytes.AsSpan(PngWidthOffset);
        var heightBytes = bytes.AsSpan(PngHeightOffset);
        int width = BinaryPrimitives.ReadInt32BigEndian(widthBytes);
        int height = BinaryPrimitives.ReadInt32BigEndian(heightBytes);
        if (width is < 1 or > MaximumPreviewDimension || height is < 1 or > MaximumPreviewDimension)
        {
            throw new InvalidDataException("Character preview is too large.");
        }
    }
}
