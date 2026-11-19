using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

public static partial class RosterCard
{
    private const int CardFooterBytes = 20;
    private const int CardFooterMarkerBytes = 8;
    private const int MaximumAppearanceBytes = 64 * 1024 * 1024;
    private const int ChecksumTableEntries = 256;
    private const int ChecksumByteMask = ChecksumTableEntries - 1;
    private static readonly uint[] AppearanceChecksumTable = BuildAppearanceChecksumTable();
    private sealed record SavedAppearance(CharacterAppearanceSettings? Settings)
    {
        public bool EyeTextureEdited
        {
            get; init;
        }
        public bool EyeHighlightEdited
        {
            get; init;
        }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public JsonElement ExtendedPersonalityId
        {
            get; init;
        }
    }

    private static int? ReadExtendedPersonality(SavedAppearance? appearance)
    {
        return appearance?.ExtendedPersonalityId is { ValueKind: JsonValueKind.Number } id &&
            id.TryGetInt32(out int personality) && personality > byte.MaxValue ? personality : null;
    }

    private static SavedAppearance? ReadAppearance(ReadOnlySpan<byte> preview)
    {
        for (int chunkOffset = PngSignatureBytes; chunkOffset <= preview.Length - PngChunkOverheadBytes;)
        {
            int chunkPayloadBytes = BinaryPrimitives.ReadInt32BigEndian(preview[chunkOffset..]);
            int typeOffset = chunkOffset + sizeof(int);
            int payloadOffset = typeOffset + PngChunkTypeBytes;
            if (preview.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("arAp"u8))
            {
                if (chunkPayloadBytes > MaximumAppearanceBytes)
                {
                    throw new InvalidDataException("Character appearance data is too large.");
                }
                var chunk = preview.Slice(typeOffset, PngChunkTypeBytes + chunkPayloadBytes);
                uint checksum = BinaryPrimitives.ReadUInt32BigEndian(preview[(payloadOffset + chunkPayloadBytes)..]);
                if (AppearanceChecksum(chunk) != checksum)
                {
                    throw new InvalidDataException("Character appearance checksum failed.");
                }
                try
                {
                    var state = JsonSerializer.Deserialize<SavedAppearance>(preview.Slice(payloadOffset, chunkPayloadBytes)) ?? throw new InvalidDataException("Character appearance data is empty.");
                    CharacterMeshVisibility.Validate(state.Settings);
                    CharacterCardAssets.Validate(state.Settings, []);
                    return state;
                }
                catch (JsonException error)
                {
                    throw new InvalidDataException("Invalid character appearance data.", error);
                }
            }
            chunkOffset += chunkPayloadBytes + PngChunkOverheadBytes;
        }

        return null;
    }

    internal static ReadOnlySpan<byte> AauChunk(ReadOnlySpan<byte> preview)
    {
        int end = preview.Length - PngChunkOverheadBytes;
        for (int offset = PngSignatureBytes; offset < end;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(preview[offset..]);
            int typeOffset = offset + sizeof(int);
            int chunkBytes = length + PngChunkOverheadBytes;
            if (preview.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("aaUd"u8))
            {
                return preview.Slice(offset, chunkBytes);
            }
            offset += chunkBytes;
        }

        return [];
    }

    internal static void WriteAppearancePreview(
        BinaryWriter writer,
        RosterMember member,
        ReadOnlySpan<byte> preview,
        ReadOnlySpan<byte> aauChunk)
    {
        bool needsFilename = member.CardFilename.Length > 0 && ReadFilename(preview) != member.CardFilename;
        writer.Write(preview[..PngSignatureBytes]);
        int endChunkOffset = preview.Length - PngChunkOverheadBytes;
        for (int chunkOffset = PngSignatureBytes; chunkOffset < endChunkOffset;)
        {
            int chunkPayloadBytes = BinaryPrimitives.ReadInt32BigEndian(preview[chunkOffset..]);
            int typeOffset = chunkOffset + sizeof(int);
            var chunkType = preview.Slice(typeOffset, PngChunkTypeBytes);
            int chunkBytes = chunkPayloadBytes + PngChunkOverheadBytes;
            bool replacedChunk = chunkType.SequenceEqual("arAp"u8) || chunkType.SequenceEqual("aaUd"u8);
            bool oldFilename = needsFilename && chunkType.SequenceEqual("iTXt"u8) && preview.Slice(typeOffset + PngChunkTypeBytes, chunkPayloadBytes).StartsWith(FilenameTag);
            if (!replacedChunk && !oldFilename)
            {
                writer.Write(preview.Slice(chunkOffset, chunkBytes));
            }
            chunkOffset += chunkBytes;
        }
        if (needsFilename)
        {
            WriteFilename(writer, member.CardFilename);
        }
        bool hasEyeEdits = !aauChunk.IsEmpty && (member.EyeTextureEdited || member.EyeHighlightEdited);
        bool hasExtendedPersonality = member.Personality > byte.MaxValue;
        if (member.Appearance is not null || hasEyeEdits || hasExtendedPersonality)
        {
            var state = new SavedAppearance(member.Appearance)
            {
                EyeTextureEdited = member.EyeTextureEdited,
                EyeHighlightEdited = member.EyeHighlightEdited,
                ExtendedPersonalityId = hasExtendedPersonality ? JsonSerializer.SerializeToElement(member.Personality) : default
            };
            byte[] appearancePayload = JsonSerializer.SerializeToUtf8Bytes(state);
            if (appearancePayload.Length > MaximumAppearanceBytes)
            {
                throw new InvalidDataException("Character appearance data is too large.");
            }
            WriteAppearanceChunk(writer, appearancePayload);
        }
        writer.Write(aauChunk);
        writer.Write(preview[endChunkOffset..]);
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

    internal static uint AppearanceChecksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte chunkByte in bytes)
        {
            uint index = (crc ^ chunkByte) & ChecksumByteMask;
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
