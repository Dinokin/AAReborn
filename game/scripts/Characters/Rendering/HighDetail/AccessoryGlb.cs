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

    internal static Node3D? Import(byte[] bytes)
    {
        if (!IsSelfContained(bytes))
            return null;

        using var importer = new GltfDocument();
        using var state = new GltfState { HandleBinaryImageMode = GltfState.HandleBinaryImageModeEnum.EmbedAsUncompressed, CreateAnimations = false };
        if (importer.AppendFromBuffer(bytes, "", state) != Error.Ok)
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

    private static bool IsSelfContained(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderSize + ChunkHeaderSize || !bytes.StartsWith("glTF"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) != 2 ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..]) != bytes.Length)
            return false;

        var chunks = bytes[HeaderSize..];
        uint jsonLength = BinaryPrimitives.ReadUInt32LittleEndian(chunks);
        if (BinaryPrimitives.ReadUInt32LittleEndian(chunks[4..]) != JsonChunk || jsonLength > chunks.Length - ChunkHeaderSize)
            return false;

        var json = chunks.Slice(ChunkHeaderSize, (int)jsonLength);
        var binary = chunks[(ChunkHeaderSize + json.Length)..];
        if (!binary.IsEmpty && (binary.Length < ChunkHeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(binary[4..]) != BinaryChunk ||
            BinaryPrimitives.ReadUInt32LittleEndian(binary) != binary.Length - ChunkHeaderSize))
            return false;

        try
        {
            var reader = new Utf8JsonReader(json);
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("uri"u8))
                    continue;
                if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                    return false;
                if (reader.ValueIsEscaped ? !reader.GetString()!.StartsWith("data:", StringComparison.Ordinal) : !reader.ValueSpan.StartsWith("data:"u8))
                    return false;
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
