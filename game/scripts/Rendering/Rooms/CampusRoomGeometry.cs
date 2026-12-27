using System.Buffers;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;
using Godot;
using Godot.Collections;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;
using Array = Godot.Collections.Array;
using JoltGarment = AAReborn.Rendering.Characters.Shared.Physics.JoltGarment;

namespace AAReborn.Rendering.Rooms;

internal readonly record struct RoomGeometryPreparation(List<ShaderMaterial>? AdditiveMaterials, bool PrepareCollisions);

internal sealed partial class CampusRoomGeometry(XxModel model, Texture2D? additive, Func<XxFrame, XxSurface, XxMaterial, Texture2D?, Material>? materialFactory = null)
{
    private Dictionary? BuiltInTextures { get; init; }
    private Rect2 ArtworkFrame { get; init; }
    private float ArtworkWidth { get; init; }
    private bool PrepareCollisions { get; init; }
    private List<ShaderMaterial>? AdditiveMaterials { get; init; }

    internal static byte[]? ReadRoomModel(Room room, bool evening)
    {
        if (room.Model.Length == 0)
            return null;

        Assets assets = Assets.Instance;

        if (evening && assets.ReadSharedMember(Assets.RoomArtworkPack, "U_" + room.Model, true) is { } alternate)
            return alternate;

        return assets.ReadSharedMember(Assets.RoomArtworkPack, room.Model);
    }

    internal static Node3D BuildRoom(byte[] modelBytes, RoomFrame frame, Texture2D? additive, RoomGeometryPreparation preparation = default)
    {
        using Dictionary? builtInTextures = FindBuiltInTextures(modelBytes);
        XxModel model = Assets.Instance.ReadModel(modelBytes, skipTextures: builtInTextures is not null);

        return new CampusRoomGeometry(model, additive)
        {
            BuiltInTextures = builtInTextures,
            ArtworkFrame = frame.Source,
            ArtworkWidth = frame.Width,
            AdditiveMaterials = preparation.AdditiveMaterials,
            PrepareCollisions = preparation.PrepareCollisions
        }.Build();
    }

    internal Node3D Build()
    {
        using var arrays = new Array();
        arrays.Resize((int)Mesh.ArrayType.Max);

        return BuildBranch(model.Root, arrays, true);
    }

    private Node3D BuildBranch(XxFrame frame, Array arrays, bool attachmentRoot = false)
    {
        ArrayMesh? mesh = null;
        var surfaceIndex = 0;

        foreach (XxSurface surface in frame.Surfaces)
        {
            if (surface.Vertices.Length == 0 || surface.Indices.Length == 0 || surface.MaterialIndex < 0)
                continue;

            mesh ??= new ArrayMesh();
            Material material = ReadMaterial(frame, surface);
            SetSurfaceChannels(arrays, frame, surface, material);
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(surfaceIndex++, material);
        }

        // The first cloth query would otherwise build this triangle tree during room entry.
        if (PrepareCollisions && mesh is not null)
            mesh.GenerateTriangleMesh()?.Dispose();

        Node3D frameNode = mesh is not null
            ? new MeshInstance3D
            {
                Mesh = mesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            }
            : new Node3D();

        try
        {
            if (!string.IsNullOrEmpty(frame.Name))
                frameNode.Name = frame.Name;

            if (frameNode is MeshInstance3D)
                frameNode.AddToGroup(JoltGarment.CollisionGroup);

            frameNode.Transform = attachmentRoot ? Transform3D.Identity : frame.Transform;

            foreach (XxFrame childFrame in frame.Children)
                frameNode.AddChild(BuildBranch(childFrame, arrays));

            return frameNode;
        }
        catch
        {
            frameNode.Free();

            throw;
        }
    }

    private void SetSurfaceChannels(Array arrays, XxFrame frame, XxSurface surface, Material material)
    {
        int count = surface.Vertices.Length;
        Vector3[] vectors = ArrayPool<Vector3>.Shared.Rent(count * 2);
        Vector2[] textureCoordinates = ArrayPool<Vector2>.Shared.Rent(count);

        try
        {
            Span<Vector3> positions = vectors.AsSpan(0, count);
            Span<Vector3> normals = vectors.AsSpan(count, count);
            Span<Vector2> uvs = textureCoordinates.AsSpan(0, count);

            for (var index = 0; index < positions.Length; index++)
            {
                ref readonly XxVertex vertex = ref surface.Vertices[index];
                positions[index] = vertex.Position;
                normals[index] = vertex.Normal.Normalized();
                uvs[index] = vertex.Uv;
            }

            if (ArtworkFrame.Size.X > FrameSize.X && frame.Name == "MP12_O_00")
                ExtendLanding(positions);

            // Align the rail feet and submerged ends with the shadows and rungs painted into the bundled pool.
            if (BuiltInTextures is not null && frame.Name == "MP28_O_00" && material is StandardMaterial3D { AlbedoTexture: CompressedTexture2D } ladder)
            {
                const int ladderTextureSize = 512;
                Vector2 ladderUvOffset = new Vector2(-207, 5) / ladderTextureSize;

                foreach (ref Vector2 uv in uvs)
                    uv += ladderUvOffset;

                // Coverage avoids a bright fringe when the mobile renderer resolves two-bit alpha.
                ladder.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
                ladder.AlphaAntialiasingMode = BaseMaterial3D.AlphaAntiAliasing.AlphaToCoverageAndToOne;
                ladder.AlphaAntialiasingEdge = 0.1f;
            }

            using Variant vertices = positions;
            using Variant directions = normals;
            using Variant coordinates = uvs;
            using Variant indices = surface.Indices;
            arrays[(int)Mesh.ArrayType.Vertex] = vertices;
            arrays[(int)Mesh.ArrayType.Normal] = directions;
            arrays[(int)Mesh.ArrayType.TexUV] = coordinates;
            arrays[(int)Mesh.ArrayType.Index] = indices;
        }
        finally
        {
            ArrayPool<Vector3>.Shared.Return(vectors);
            ArrayPool<Vector2>.Shared.Return(textureCoordinates);
        }
    }

    // The stair mesh stops just outside the old camera crop. Move only its perimeter.
    private static void ExtendLanding(Span<Vector3> positions)
    {
        const float floorEdge = 379.3255f;
        const float leftWall = 405.0155f;
        const float rightWall = 471.1913f;
        const float floorExtension = 9;
        const float wallOverlap = 1.25f;

        foreach (ref Vector3 point in positions)
        {
            if (Mathf.IsEqualApprox(point.X, floorEdge))
                point.X -= floorExtension;

            if (Mathf.IsEqualApprox(point.Z, leftWall))
                point.Z -= wallOverlap;
            else if (Mathf.IsEqualApprox(point.Z, rightWall))
                point.Z += wallOverlap;
        }
    }
}