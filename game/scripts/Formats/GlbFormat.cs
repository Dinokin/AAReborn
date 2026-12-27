using System.Buffers.Binary;
using System.Text.Json;

namespace AAReborn.Formats;

internal static class GlbFormat
{
    private const int HeaderSize = 12;
    private const int ChunkHeaderSize = 8;
    private const uint JsonChunk = 0x4E4F534A;
    private const uint BinaryChunk = 0x004E4942;

    internal static ReadOnlySpan<byte> Signature => "glTF"u8;

    internal static BinaryDocument? ReadBinary(byte[] bytes)
    {
        const int jsonStart = HeaderSize + ChunkHeaderSize;

        if (ReadDocument(bytes, null).Length != bytes.Length || bytes.Length <= jsonStart)
            return null;

        int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(HeaderSize));

        return new BinaryDocument(bytes.AsMemory(jsonStart, length), bytes.AsMemory(jsonStart + length + ChunkHeaderSize));
    }

    internal static ReadOnlySpan<byte> ReadDocument(ReadOnlySpan<byte> bytes, Action<string>? resolveDependency)
    {
        if (bytes.Length < HeaderSize + ChunkHeaderSize || !bytes.StartsWith(Signature) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != 2 || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != bytes.Length)
            return [];

        ReadOnlySpan<byte> chunks = bytes[HeaderSize..];
        uint jsonLength = BinaryPrimitives.ReadUInt32LittleEndian(chunks);

        if (BinaryPrimitives.ReadUInt32LittleEndian(chunks[4..]) != JsonChunk || jsonLength > chunks.Length - ChunkHeaderSize)
            return [];

        ReadOnlySpan<byte> json = chunks.Slice(ChunkHeaderSize, (int)jsonLength);
        ReadOnlySpan<byte> binary = chunks[(ChunkHeaderSize + json.Length)..];

        if (!binary.IsEmpty && (binary.Length < ChunkHeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(binary[4..]) != BinaryChunk || BinaryPrimitives.ReadUInt32LittleEndian(binary) != binary.Length - ChunkHeaderSize))
            return [];

        try
        {
            var reader = new Utf8JsonReader(json);
            var resourceTable = false;

            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                    continue;

                if (reader.CurrentDepth == 1)
                    resourceTable = reader.ValueTextEquals("buffers"u8) || reader.ValueTextEquals("images"u8);

                if (!reader.ValueTextEquals("uri"u8) || (resolveDependency is not null && (!resourceTable || reader.CurrentDepth != 3)))
                    continue;

                if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                    return [];

                if (reader.ValueIsEscaped ? reader.GetString()!.StartsWith("data:", StringComparison.Ordinal) : reader.ValueSpan.StartsWith("data:"u8))
                    continue;

                if (resolveDependency is null)
                    return [];

                string dependency = Uri.UnescapeDataString(reader.GetString()!).Replace('\\', '/');

                if (Path.IsPathRooted(dependency) || Uri.TryCreate(dependency, UriKind.Absolute, out _))
                    throw new InvalidDataException($"GLB dependency '{dependency}' must be a relative file path.");

                resolveDependency(dependency);
            }

            // For a JSON-only GLB, Godot otherwise tries to read another chunk header past EOF.
            return binary.IsEmpty ? json : bytes;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    internal readonly record struct BinaryDocument(ReadOnlyMemory<byte> Json, ReadOnlyMemory<byte> Buffer);
}