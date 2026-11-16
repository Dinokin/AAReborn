using System.Buffers.Binary;
using System.Text.Json;

public static partial class RosterCard
{
    private const int CardFooterBytes = 20;
    private const int CardFooterMarkerBytes = 8;
    private const int MaximumAppearanceBytes = 64 * 1024 * 1024;
    private const int ChecksumTableEntries = 256;
    private const int ChecksumByteMask = ChecksumTableEntries - 1;
    private static readonly uint[] AppearanceChecksumTable = BuildAppearanceChecksumTable();
    private sealed record SavedAppearance(CharacterAppearanceSettings? Settings, byte[]? ImportedCard);

    internal static byte[] AppearanceSource(byte[] card)
    {
        int previewLength = PreviewLength(card);
        var state = ReadAppearance(card.AsSpan(0, previewLength));

        return state?.ImportedCard ?? card;
    }

    private static SavedAppearance? ReadAppearance(ReadOnlySpan<byte> preview)
    {
        for (int offset = PngSignatureBytes; offset <= preview.Length - PngChunkOverheadBytes;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(preview[offset..]);
            int typeOffset = offset + sizeof(int);
            int payloadOffset = typeOffset + PngChunkTypeBytes;
            if (preview.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("arAp"u8))
            {
                if (length > MaximumAppearanceBytes)
                {
                    throw new InvalidDataException("Character appearance data is too large.");
                }
                var chunk = preview.Slice(typeOffset, PngChunkTypeBytes + length);
                uint checksum = BinaryPrimitives.ReadUInt32BigEndian(preview[(payloadOffset + length)..]);
                if (AppearanceChecksum(chunk) != checksum)
                {
                    throw new InvalidDataException("Character appearance checksum failed.");
                }
                try
                {
                    var state = JsonSerializer.Deserialize<SavedAppearance>(preview.Slice(payloadOffset, length)) ?? throw new InvalidDataException("Character appearance data is empty.");
                    CharacterMeshVisibility.Validate(state.Settings);
                    CharacterCardAssets.Validate(state.Settings, []);
                    if (state.ImportedCard is { Length: > 0 } imported)
                    {
                        PreviewLength(imported);
                    }

                    return state;
                }
                catch (JsonException error)
                {
                    throw new InvalidDataException("Invalid character appearance data.", error);
                }
            }
            offset += length + PngChunkOverheadBytes;
        }

        return null;
    }

    private static void WriteAppearancePreview(BinaryWriter writer, RosterMember member, ReadOnlySpan<byte> preview)
    {
        bool needsFilename = member.CardFilename.Length > 0 && ReadFilename(preview) != member.CardFilename;
        bool hasAppearance = member.Appearance is not null || member.ImportedCardData is not null;
        if (!needsFilename && !hasAppearance)
        {
            writer.Write(preview);

            return;
        }

        writer.Write(preview[..PngSignatureBytes]);
        int end = preview.Length - PngChunkOverheadBytes;
        for (int offset = PngSignatureBytes; offset < end;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(preview[offset..]);
            int typeOffset = offset + sizeof(int);
            var type = preview.Slice(typeOffset, PngChunkTypeBytes);
            int chunkBytes = length + PngChunkOverheadBytes;
            bool oldAppearance = type.SequenceEqual("arAp"u8);
            bool oldFilename = needsFilename && type.SequenceEqual("iTXt"u8) && preview.Slice(typeOffset + PngChunkTypeBytes, length).StartsWith(FilenameTag);
            if (!oldAppearance && !oldFilename)
            {
                writer.Write(preview.Slice(offset, chunkBytes));
            }
            offset += chunkBytes;
        }
        if (needsFilename)
        {
            WriteFilename(writer, member.CardFilename);
        }
        if (hasAppearance)
        {
            var state = new SavedAppearance(member.Appearance, member.ImportedCardData);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(state);
            if (bytes.Length > MaximumAppearanceBytes)
            {
                throw new InvalidDataException("Character appearance data is too large.");
            }
            WriteAppearanceChunk(writer, bytes);
        }
        writer.Write(preview[end..]);
    }

    private static void WriteAppearanceChunk(BinaryWriter writer, byte[] payload)
    {
        Span<byte> word = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteInt32BigEndian(word, payload.Length);
        writer.Write(word);
        var chunk = new byte[PngChunkTypeBytes + payload.Length];
        "arAp"u8.CopyTo(chunk);
        payload.CopyTo(chunk, PngChunkTypeBytes);
        writer.Write(chunk);
        uint checksum = AppearanceChecksum(chunk);
        BinaryPrimitives.WriteUInt32BigEndian(word, checksum);
        writer.Write(word);
    }

    private static uint AppearanceChecksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            uint index = (crc ^ value) & ChecksumByteMask;
            crc = (crc >> BitsPerByte) ^ AppearanceChecksumTable[index];
        }

        return ~crc;
    }

    private static uint[] BuildAppearanceChecksumTable()
    {
        var table = new uint[ChecksumTableEntries];
        for (uint index = 0; index < table.Length; index++)
        {
            uint crc = index;
            for (int bit = 0; bit < BitsPerByte; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : CrcPolynomial);
            }
            table[index] = crc;
        }

        return table;
    }
}
