using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int MaximumAppearanceBytes = 64 * 1024 * 1024;
    private const int MaximumAppearanceRows = 65_536;
    private const int AppearanceVersion = 1;
    private const int ChecksumTableEntries = 256;
    private const int ChecksumByteMask = ChecksumTableEntries - 1;
    private static readonly uint[] AppearanceChecksumTable = BuildAppearanceChecksumTable();
    private static readonly Encoding AppearanceEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    internal sealed record SavedAppearance(CharacterAppearanceSettings? Settings, int? ExtendedPersonalityId);

    private enum AppearanceRecord : uint
    {
        Version = 0x73726556,
        FileOverrides = 0x7372764F,
        MeshVisibility = 0x7369564D,
        ExtendedPersonality = 0x73726550
    }

    private static SavedAppearance? ReadAppearance(ReadOnlyMemory<byte> source)
    {
        var preview = source.Span;
        for (int chunkOffset = PngSignatureBytes; chunkOffset <= preview.Length - PngChunkOverheadBytes;)
        {
            int chunkPayloadBytes = BinaryPrimitives.ReadInt32BigEndian(preview[chunkOffset..]);
            int typeOffset = chunkOffset + sizeof(int);
            int payloadOffset = typeOffset + PngChunkTypeBytes;
            if (preview.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("arAp"u8))
            {
                if (chunkPayloadBytes > MaximumAppearanceBytes)
                    throw new InvalidDataException("Character appearance data is too large.");

                var chunk = preview.Slice(typeOffset, PngChunkTypeBytes + chunkPayloadBytes);
                uint checksum = BinaryPrimitives.ReadUInt32BigEndian(preview[(payloadOffset + chunkPayloadBytes)..]);
                if (AppearanceChecksum(chunk) != checksum)
                    throw new InvalidDataException("Character appearance checksum failed.");

                try
                {
                    return ReadAppearancePayload(source.Slice(payloadOffset, chunkPayloadBytes));
                }
                catch (Exception error) when (error is EndOfStreamException or FormatException or DecoderFallbackException)
                {
                    throw new InvalidDataException("Invalid character appearance data.", error);
                }
            }
            chunkOffset += chunkPayloadBytes + PngChunkOverheadBytes;
        }

        return null;
    }

    private static SavedAppearance ReadAppearancePayload(ReadOnlyMemory<byte> payload)
    {
        using var stream = BinaryFormat.Open(payload);
        using var reader = new BinaryReader(stream, AppearanceEncoding);
        if ((AppearanceRecord)reader.ReadUInt32() != AppearanceRecord.Version || reader.ReadInt32() != AppearanceVersion)
            throw new InvalidDataException("Unsupported character appearance version.");

        CharacterFileOverride[]? fileOverrides = null;
        CharacterMeshVisibilityOverride[]? meshVisibility = null;
        int? extendedPersonality = null;
        while (stream.Position < stream.Length)
        {
            switch ((AppearanceRecord)reader.ReadUInt32())
            {
                case AppearanceRecord.FileOverrides:
                    fileOverrides = ReadFileOverrides(reader);
                    break;
                case AppearanceRecord.MeshVisibility:
                    meshVisibility = ReadMeshVisibility(reader);
                    break;
                case AppearanceRecord.ExtendedPersonality:
                    int personality = reader.ReadInt32();
                    if (personality <= byte.MaxValue)
                        throw new InvalidDataException("Invalid extended personality.");
                    extendedPersonality = personality;
                    break;
                case AppearanceRecord.Version:
                default:
                    throw new InvalidDataException("Invalid character appearance record.");
            }
        }

        CharacterAppearanceSettings? settings = fileOverrides is null && meshVisibility is null
            ? null
            : new()
            {
                FileOverrides = fileOverrides,
                MeshVisibility = meshVisibility
            };
        CharacterMeshVisibility.Validate(settings);
        AauCardMetadata.ValidateCardAssets(settings, []);

        return new(settings, extendedPersonality);
    }

    private static int ReadAppearanceCount(BinaryReader reader)
    {
        int count = reader.ReadInt32();
        if (count is < 0 or > MaximumAppearanceRows)
            throw new InvalidDataException("Invalid character appearance record count.");

        return count;
    }

    private static CharacterFileOverride[] ReadFileOverrides(BinaryReader reader)
    {
        var rules = new CharacterFileOverride[ReadAppearanceCount(reader)];
        for (int index = 0; index < rules.Length; index++)
            rules[index] = new(reader.ReadString(), reader.ReadString());

        return rules;
    }

    private static CharacterMeshVisibilityOverride[] ReadMeshVisibility(BinaryReader reader)
    {
        var rules = new CharacterMeshVisibilityOverride[ReadAppearanceCount(reader)];
        for (int index = 0; index < rules.Length; index++)
        {
            rules[index] = new(reader.ReadString(), reader.ReadString(), reader.ReadBoolean())
            {
                UseCase = (WardrobeSlot)reader.ReadByte()
            };
        }

        return rules;
    }

    internal static ReadOnlySpan<byte> AauChunkFromCard(ReadOnlySpan<byte> card)
    {
        return AauChunk(card[..PreviewLength(card)]);
    }

    internal static ReadOnlyMemory<byte> AauChunkMemory(byte[] card, int previewLength)
    {
        return card.AsMemory(FindChunk(card.AsSpan(0, previewLength)));
    }

    internal static ReadOnlySpan<byte> AauChunk(ReadOnlySpan<byte> preview)
    {
        return preview[FindChunk(preview)];
    }

    private static Range FindChunk(ReadOnlySpan<byte> preview)
    {
        int end = preview.Length - PngChunkOverheadBytes;
        for (int offset = PngSignatureBytes; offset < end;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(preview[offset..]);
            int typeOffset = offset + sizeof(int);
            int chunkBytes = length + PngChunkOverheadBytes;
            if (preview.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("aaUd"u8))
            {
                return offset..(offset + chunkBytes);
            }
            offset += chunkBytes;
        }

        return 0..0;
    }

    internal static void WriteAppearancePreview(
        BinaryWriter writer,
        RosterMember member,
        ReadOnlySpan<byte> preview,
        ReadOnlySpan<byte> aauChunk)
    {
        writer.Write(preview[..PngSignatureBytes]);
        int endChunkOffset = preview.Length - PngChunkOverheadBytes;
        for (int chunkOffset = PngSignatureBytes; chunkOffset < endChunkOffset;)
        {
            int chunkPayloadBytes = BinaryPrimitives.ReadInt32BigEndian(preview[chunkOffset..]);
            int typeOffset = chunkOffset + sizeof(int);
            var chunkType = preview.Slice(typeOffset, PngChunkTypeBytes);
            int chunkBytes = chunkPayloadBytes + PngChunkOverheadBytes;
            bool replacedChunk = chunkType.SequenceEqual("arAp"u8) || chunkType.SequenceEqual("aaUd"u8);
            if (!replacedChunk)
                writer.Write(preview.Slice(chunkOffset, chunkBytes));

            chunkOffset += chunkBytes;
        }

        if (member.Appearance is { FileOverrides: not null } or { MeshVisibility: not null } || member.Personality > byte.MaxValue)
            WriteAppearance(writer, member);

        writer.Write(aauChunk);
        writer.Write(preview[endChunkOffset..]);
    }

    private static void WriteAppearance(BinaryWriter writer, RosterMember member)
    {
        using var stream = new MemoryStream();
        using var payload = new BinaryWriter(stream, AppearanceEncoding);
        payload.Write((uint)AppearanceRecord.Version);
        payload.Write(AppearanceVersion);
        if (member.Appearance?.FileOverrides is { } fileOverrides)
        {
            WriteAppearanceHeader(payload, AppearanceRecord.FileOverrides, fileOverrides.Length);
            foreach (var rule in fileOverrides)
            {
                payload.Write(rule.InputPath);
                payload.Write(rule.OutputPath);
            }
        }
        if (member.Appearance?.MeshVisibility is { } meshVisibility)
        {
            WriteAppearanceHeader(payload, AppearanceRecord.MeshVisibility, meshVisibility.Length);
            foreach (var rule in meshVisibility)
            {
                payload.Write(rule.Model);
                payload.Write(rule.Frame);
                payload.Write(rule.Visible);
                payload.Write((byte)rule.UseCase);
            }
        }
        if (member.Personality > byte.MaxValue)
        {
            payload.Write((uint)AppearanceRecord.ExtendedPersonality);
            payload.Write(member.Personality);
        }
        if (stream.Length > MaximumAppearanceBytes)
            throw new InvalidDataException("Character appearance data is too large.");

        WriteAppearanceChunk(writer, stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    private static void WriteAppearanceHeader(BinaryWriter writer, AppearanceRecord record, int count)
    {
        if (count > MaximumAppearanceRows)
            throw new InvalidDataException("Too many character appearance records.");

        writer.Write((uint)record);
        writer.Write(count);
    }

    private static void WriteAppearanceChunk(BinaryWriter writer, ReadOnlySpan<byte> payload)
    {
        Span<byte> word = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteInt32BigEndian(word, payload.Length);
        writer.Write(word);
        var chunk = new byte[PngChunkTypeBytes + payload.Length];
        "arAp"u8.CopyTo(chunk);
        payload.CopyTo(chunk.AsSpan(PngChunkTypeBytes));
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
