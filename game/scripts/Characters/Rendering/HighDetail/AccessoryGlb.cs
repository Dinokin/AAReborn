using System.Buffers.Binary;
using System.Text.Json;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal static class AccessoryGlb
{
    private const int HeaderSize = 12;
    private const int ChunkHeaderSize = 8;
    private const uint JsonChunk = 0x4E4F534A;
    private const uint BinaryChunk = 0x004E4942;

    internal static Node3D? Import(byte[] bytes, string? source = null, Func<string, string>? stageDependency = null)
    {
        var document = ReadDocument(bytes, ref source, stageDependency);
        if (document.IsEmpty)
            return null;

        using var importer = new GltfDocument();
        using var state = new GltfState { HandleBinaryImageMode = GltfState.HandleBinaryImageModeEnum.EmbedAsUncompressed, CreateAnimations = false };
        // Godot takes the base directory of this argument when resolving relative buffer and image URIs.
        if (importer.AppendFromBuffer(document, source?.Replace('\\', '/') ?? "", state, 0) != Error.Ok)
            return null;

        if (importer.GenerateScene(state) is not { } imported)
            return null;

        bool hasMesh = false;
        var root = KeepVisuals(imported);
        if (hasMesh)
            return root;

        root.Free();
        return null;

        Node3D KeepVisuals(Node node)
        {
            if (node.GetType() != typeof(Node3D) && node is not (MeshInstance3D or Skeleton3D or BoneAttachment3D))
            {
                var pivot = new Node3D { Name = node.Name };
                if (node is Node3D spatial)
                {
                    pivot.Transform = spatial.Transform;
                    pivot.Visible = spatial.Visible;
                }
                node.ReplaceBy(pivot);
                node.Free();
                node = pivot;
            }
            if (node is MeshInstance3D { Mesh: { } mesh } && mesh.GetSurfaceCount() != 0)
                hasMesh = true;
            for (int index = 0, count = node.GetChildCount(); index < count; index++)
                KeepVisuals(node.GetChild(index));

            return (Node3D)node;
        }
    }

    private static ReadOnlySpan<byte> ReadDocument(ReadOnlySpan<byte> bytes, ref string? source, Func<string, string>? stageDependency)
    {
        if (bytes.Length < HeaderSize + ChunkHeaderSize || !bytes.StartsWith("glTF"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != 2 ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != bytes.Length)
            return [];

        var chunks = bytes[HeaderSize..];
        uint jsonLength = BinaryPrimitives.ReadUInt32LittleEndian(chunks);
        if (BinaryPrimitives.ReadUInt32LittleEndian(chunks[4..]) != JsonChunk || jsonLength > chunks.Length - ChunkHeaderSize)
            return [];

        var json = chunks.Slice(ChunkHeaderSize, (int)jsonLength);
        var binary = chunks[(ChunkHeaderSize + json.Length)..];
        if (!binary.IsEmpty && (binary.Length < ChunkHeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(binary[4..]) != BinaryChunk ||
            BinaryPrimitives.ReadUInt32LittleEndian(binary) != binary.Length - ChunkHeaderSize))
            return [];

        try
        {
            var reader = new Utf8JsonReader(json);
            bool resourceTable = false;
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                    continue;
                if (reader.CurrentDepth == 1)
                    resourceTable = reader.ValueTextEquals("buffers"u8) || reader.ValueTextEquals("images"u8);
                if (!reader.ValueTextEquals("uri"u8) || (source is not null && (!resourceTable || reader.CurrentDepth != 3)))
                    continue;
                if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                    return [];
                if (reader.ValueIsEscaped ? reader.GetString()!.StartsWith("data:", StringComparison.Ordinal) : reader.ValueSpan.StartsWith("data:"u8))
                    continue;
                if (source is null)
                    return [];

                string dependency = Uri.UnescapeDataString(reader.GetString()!).Replace('\\', '/');
                if (Path.IsPathRooted(dependency) || Uri.TryCreate(dependency, UriKind.Absolute, out _))
                    throw new InvalidDataException($"GLB dependency '{dependency}' must be a relative file path.");
                if (stageDependency is not null)
                {
                    source = stageDependency(dependency);
                    continue;
                }
                string path = Path.GetFullPath(dependency, Path.GetDirectoryName(source)!);
                if (!File.Exists(path))
                    throw new FileNotFoundException($"Missing GLB dependency '{dependency}' in '{source}'.", path);
            }

            // For a JSON-only GLB, Godot otherwise tries to read another chunk header past EOF.
            return binary.IsEmpty ? json : bytes;
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
