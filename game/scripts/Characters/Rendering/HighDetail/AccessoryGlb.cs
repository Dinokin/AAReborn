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

    internal static Node3D? Import(byte[] bytes, string? source = null, Func<string, string>? resolveDependency = null, Action<GltfState, Node3D>? onImport = null)
    {
        ReadOnlySpan<byte> document = ReadDocument(bytes, resolveDependency is null ? null : SetDependencyOrigin);

        if (document.IsEmpty)
            return null;

        using var importer = new GltfDocument();

        using var state = new GltfState
        {
            HandleBinaryImageMode = GltfState.HandleBinaryImageModeEnum.EmbedAsUncompressed,
            CreateAnimations = false
        };

        // Godot takes the base directory of this argument when resolving relative buffer and image URIs.
        if (importer.AppendFromBuffer(document, source?.Replace('\\', '/') ?? "", state, 0) != Error.Ok)
            return null;

        if (importer.GenerateScene(state) is not { } imported)
            return null;

        var hasMesh = false;
        Node3D root = KeepVisuals(imported);

        if (hasMesh)
            try
            {
                onImport?.Invoke(state, root);

                return root;
            }
            catch
            {
                root.Free();

                throw;
            }

        root.Free();

        return null;

        void SetDependencyOrigin(string relative)
        {
            source = resolveDependency!(relative);
        }

        Node3D KeepVisuals(Node node)
        {
            if (node.GetType() != typeof(Node3D) && node is not (MeshInstance3D or Skeleton3D or BoneAttachment3D))
            {
                var pivot = new Node3D
                {
                    Name = node.Name
                };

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

    internal static ReadOnlySpan<byte> ReadDocument(ReadOnlySpan<byte> bytes, Action<string>? resolveDependency)
    {
        if (bytes.Length < HeaderSize + ChunkHeaderSize || !bytes.StartsWith("glTF"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != 2 || BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != bytes.Length)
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
}