using System.Text.Json;
using System.Buffers.Binary;

internal static class CreatorCardFile
{
    internal const string Extension = ".png";
    private const int MaximumBytes = 64 * 1024 * 1024;

    internal static CreatorDocument Read(string path)
    {
        return Read(path, out _);
    }

    internal static CreatorDocument Read(string path, out bool original)
    {
        if (new FileInfo(path).Length > MaximumBytes)
        {
            throw new InvalidDataException("Character card is too large.");
        }

        byte[] bytes = File.ReadAllBytes(path);
        byte[]? payload = ReadPayload(bytes);
        original = payload is null;
        if (original)
        {
            return CreatorDocument.Import(bytes, Path.GetFileName(path));
        }

        try
        {
            var document = JsonSerializer.Deserialize<CreatorDocument>(payload!) ?? throw new InvalidDataException("Empty character card.");
            if (document.Format != "AAReborn.Character" || document.Version != 1)
            {
                throw new InvalidDataException("Unsupported character card version.");
            }

            if (document.Values is null || document.ImportedCard is null || document.Cover is null ||
                document.Portrait is null || document.Wardrobe is null || document.Family is null || document.Given is null ||
                document.Description is null || !Guid.TryParseExact(document.Id, "N", out _) ||
                document.Family.EnumerateRunes().Count() > 64 || document.Given.EnumerateRunes().Count() > 64 || document.Description.Length > 4096 ||
                document.Family.Contains('\n') || document.Family.Contains('\r') || document.Given.Contains('\n') || document.Given.Contains('\r'))
            {
                throw new InvalidDataException("Invalid character card fields.");
            }

            ValidatePreview(document.Cover);
            ValidatePreview(document.Portrait);
            document.ToMember(Path.GetFileName(path));

            return document;
        }
        catch (JsonException e) { throw new InvalidDataException("Invalid character card.", e); }
    }

    internal static string Save(CreatorDocument document, string directory, string? overwrite = null)
    {
        if (document.Format != "AAReborn.Character" || document.Version != 1 || !Guid.TryParseExact(document.Id, "N", out _))
        {
            throw new InvalidDataException("Invalid character document identity.");
        }

        document.ToMember();
        Directory.CreateDirectory(directory);
        string path = overwrite ?? Path.Combine(directory, document.Id + Extension);
        if (!Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFullPath(Path.GetDirectoryName(path)!).Equals(Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase))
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
            Read(path, out bool original);
            if (original)
            {
                throw new IOException("Original cards are import-only. Save this character as a new card.");
            }
        }
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(document);
        ValidatePreview(document.Cover);
        if (document.Cover.Length == 0)
        {
            throw new InvalidDataException("A card preview image is required before saving.");
        }

        byte[] bytes = Embed(document.Cover, payload);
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

    // arCd: ancillary, private, reserved-bit valid, safe-to-copy PNG chunk.
    // Standard viewers ignore it and display the normal IDAT image.
    private static byte[]? ReadPayload(byte[] png)
    {
        int end = RosterCard.PreviewLength(png);
        byte[]? result = null;
        for (int offset = 8; offset < end;)
        {
            int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset)));
            var chunk = png.AsSpan(offset + 4, length + 4);
            if (chunk[..4].SequenceEqual("arCd"u8))
            {
                if (result is not null)
                {
                    throw new InvalidDataException("Duplicate character data chunks.");
                }

                uint crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset + 8 + length));
                if (Checksum(chunk) != crc)
                {
                    throw new InvalidDataException("Character card data checksum failed.");
                }

                result = chunk[4..].ToArray();
            }
            offset += length + 12;
        }

        return result;
    }

    internal static byte[] Embed(byte[] preview, byte[] payload)
    {
        ValidatePreview(preview);
        if (preview.Length == 0 || preview.Length + (long)payload.Length + 12 > MaximumBytes)
        {
            throw new InvalidDataException("Invalid card image or character data size.");
        }

        using var stream = new MemoryStream();
        // Copy the preview's chunks, dropping any prior AAReborn payload.
        stream.Write(preview.AsSpan(0, 8));
        for (int offset = 8; offset < preview.Length - 12;)
        {
            int length = (int)BinaryPrimitives.ReadUInt32BigEndian(preview.AsSpan(offset));
            if (!preview.AsSpan(offset + 4, 4).SequenceEqual("arCd"u8))
            {
                stream.Write(preview.AsSpan(offset, length + 12));
            }

            offset += length + 12;
        }
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(word, (uint)payload.Length);
        stream.Write(word);
        byte[] chunk = new byte[payload.Length + 4];
        "arCd"u8.CopyTo(chunk);
        payload.CopyTo(chunk, 4);
        stream.Write(chunk);
        BinaryPrimitives.WriteUInt32BigEndian(word, Checksum(chunk));
        stream.Write(word);
        stream.Write(preview.AsSpan(preview.Length - 12));

        return stream.ToArray();
    }

    private static uint Checksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320u);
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

        if (bytes.Length > 16 * 1024 * 1024 || RosterCard.PreviewLength(bytes) != bytes.Length || bytes.Length < 24)
        {
            throw new InvalidDataException("Invalid character preview image.");
        }

        int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
        int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
        if (width is < 1 or > 4096 || height is < 1 or > 4096)
        {
            throw new InvalidDataException("Character preview is too large.");
        }
    }
}
