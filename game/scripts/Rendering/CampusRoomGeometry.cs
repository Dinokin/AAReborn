using System.Buffers;
using System.IO.Hashing;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Settings;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;
using JoltGarment = AAReborn.Rendering.Characters.Shared.Physics.JoltGarment;

namespace AAReborn.Rendering;

internal readonly record struct CampusRoomTexture(Texture2D? Texture, bool HasAlpha);

internal sealed class CampusRoomGeometry(XxModel model, Texture2D? additive, Func<XxFrame, XxSurface, XxMaterial, Texture2D?, Material>? materialFactory = null)
{
    private const int BlendModeShift = 2;
    private const int BlendModeMask = 7;
    private const int AlphaBlendMode = 3;
    private const int DisableAlphaDepthWriteFlag = 0x80;
    private const float RoomCutoutThreshold = 0.5f;
    internal static readonly StringName DisplayRgb = "room_display_rgb";
    private static readonly StringName RoomTexture = "room_texture";
    private static readonly StringName RoomColor = "room_color";
    private static readonly StringName AlphaCutoff = "alpha_cutoff";
    internal static readonly Shader AdditiveShader = GD.Load<Shader>("res://game/shaders/room_additive.gdshader");
    private static readonly Shader OpaqueShader = GD.Load<Shader>("res://game/shaders/room_opaque.gdshader");

    private static readonly Shader TwoSidedOpaqueShader = new()
    {
        Code = OpaqueShader.Code.Replace("cull_front", "cull_disabled", StringComparison.Ordinal)
    };

    private static readonly Resource ObjectSources = GD.Load<Resource>("res://game/textures/backgrounds/objects/sources.tres");
    private readonly System.Collections.Generic.Dictionary<(int, bool, bool, bool), Material> _materials = [];
    private readonly System.Collections.Generic.Dictionary<string, CampusRoomTexture> _textures = new(StringComparer.OrdinalIgnoreCase);
    private System.Collections.Generic.Dictionary<string, CampusRoomTexture>? _texturesWithoutMipmaps;

    internal Dictionary? BuiltInTextures { get; init; }
    internal Rect2 ArtworkFrame { get; init; }
    internal float ArtworkWidth { get; init; }
    internal bool PrepareCollisions { get; init; }
    internal List<ShaderMaterial>? AdditiveMaterials { get; init; }

    internal static Dictionary? FindBuiltInTextures(byte[] modelBytes)
    {
        if (!GameSettings.Instance.UseBuiltInBackgrounds)
            return null;

        // Identify the complete model before the reader copies its embedded textures.
        using var key = new StringName($"t{XxHash3.HashToUInt64(modelBytes):X16}");
        using Variant sources = ObjectSources.GetMeta(key, false);

        return sources.VariantType == Variant.Type.Dictionary ? sources.AsGodotDictionary() : null;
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

            if (ArtworkFrame.Size.X > OriginalCampusRooms.FrameSize.X && frame.Name == "MP12_O_00")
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

    internal Material ReadMaterial(XxFrame frame, XxSurface surface, bool omitMipmaps = false)
    {
        ref readonly XxMaterial native = ref model.Materials[surface.MaterialIndex];

        // A supplied renderer may consume additional per-surface fields (blend,
        // cutoff and shadow parameters). Do not alias those through the room cache.
        if (materialFactory is not null)
        {
            Material custom = materialFactory(frame, surface, native, ReadTexture(native.Texture, omitMipmaps).Texture);
            custom.ResourceName = native.Name;

            return custom;
        }

        bool alphaBlend = ((surface.Flags >> BlendModeShift) & BlendModeMask) == AlphaBlendMode;
        bool alphaDepthWrite = alphaBlend && (surface.Flags & DisableAlphaDepthWriteFlag) == 0;
        (int MaterialIndex, bool TwoSided, bool alphaBlend, bool alphaDepthWrite) materialCacheKey = (surface.MaterialIndex, surface.TwoSided, alphaBlend, alphaDepthWrite);

        if (_materials.TryGetValue(materialCacheKey, out Material? material))
            return material;

        (Texture2D? texture, bool hasAlpha) = ReadTexture(native.Texture);
        Color albedo = texture is null ? new Color(native.Color.R, native.Color.G, native.Color.B) : Colors.White;

        if ((additive is not null || AdditiveMaterials is not null) && texture is not null && !alphaBlend && !surface.TwoSided && !hasAlpha)
        {
            var lit = new ShaderMaterial
            {
                Shader = AdditiveShader
            };

            lit.SetShaderParameter(RoomTexture, texture);

            if (AdditiveMaterials is not null)
                AdditiveMaterials.Add(lit);
            else
                lit.SetShaderParameter("light_overlay", additive!);

            if (ArtworkWidth > OriginalCampusRooms.FrameSize.X)
                lit.SetShaderParameter("cover_aspects", new Vector2(ArtworkWidth / OriginalCampusRooms.FrameSize.Y, RoomArtwork.MaximumCoverAspect));

            lit.SetShaderParameter("overlay_center", ArtworkFrame.GetCenter());
            lit.SetShaderParameter("overlay_scale", ArtworkFrame.Size / OriginalCampusRooms.FrameSize);
            material = lit;
        }
        else if (!alphaBlend)
        {
            material = OpaqueMaterial(texture, albedo, surface.TwoSided, hasAlpha ? RoomCutoutThreshold : 0);
        }
        else
        {
            material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = alphaDepthWrite ? BaseMaterial3D.DepthDrawModeEnum.Always : BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
                AlbedoTexture = texture,
                AlbedoColor = albedo
            };
        }

        material.ResourceName = native.Name;
        _materials.Add(materialCacheKey, material);

        return material;
    }

    internal static ShaderMaterial OpaqueMaterial(Texture2D? texture, Color color, bool twoSided, float cutoff)
    {
        var material = new ShaderMaterial
        {
            Shader = twoSided ? TwoSidedOpaqueShader : OpaqueShader
        };

        if (texture is not null)
            material.SetShaderParameter(RoomTexture, texture);

        if (color != Colors.White)
            material.SetShaderParameter(RoomColor, color);

        if (cutoff > 0)
            material.SetShaderParameter(AlphaCutoff, cutoff);

        return material;
    }

    internal CampusRoomTexture ReadTexture(string name, bool omitMipmaps = false)
    {
        if (name.Length == 0)
            return default;

        System.Collections.Generic.Dictionary<string, CampusRoomTexture> textures = omitMipmaps ? _texturesWithoutMipmaps ??= new System.Collections.Generic.Dictionary<string, CampusRoomTexture>(StringComparer.OrdinalIgnoreCase) : _textures;

        if (textures.TryGetValue(name, out CampusRoomTexture texture))
            return texture;

        texture = LoadTexture(name, omitMipmaps);
        textures.Add(name, texture);

        return texture;
    }

    private CampusRoomTexture LoadTexture(string name, bool omitMipmaps)
    {
        byte[]? textureBytes;

        if (BuiltInTextures is not null)
        {
            textureBytes = Assets.Instance.ReadGlobalTexture(name);

            if (textureBytes is null)
            {
                using Variant entry = BuiltInTextures[name];
                using Array source = entry.AsGodotArray();
                using Variant textureId = source[0];
                using Variant hasAlphaChannel = source[1];
                var path = $"res://game/textures/backgrounds/objects/{textureId.AsString()}.png";

                return new CampusRoomTexture(GD.Load<CompressedTexture2D>(path), hasAlphaChannel.AsBool());
            }
        }
        else if (!model.Textures.TryGetValue(name, out textureBytes))
        {
            return default;
        }

        string extension = CharacterTextureFormat.Extension(name, textureBytes);

        if (extension == ".bmp")
            textureBytes = CharacterBitmap.RestoreSignature(textureBytes, true);

        using var image = new Image();
        Error decodeResult = extension == ".dds" ? CharacterDds.Load(image, textureBytes, true) : CharacterTextureFormat.Load(image, extension, textureBytes);

        if (decodeResult != Error.Ok)
        {
            var textureDecodeFailureMessage = $"Could not decode embedded room texture {name} ({decodeResult}).";

            throw new InvalidDataException(textureDecodeFailureMessage);
        }

        bool hasAlpha = materialFactory is null && image.DetectAlpha() != Image.AlphaMode.None;

        if (omitMipmaps)
            image.ClearMipmaps();
        else if (!image.HasMipmaps() && !image.IsCompressed())
            image.GenerateMipmaps();

        var resource = ImageTexture.CreateFromImage(image);
        resource.ResourceName = name;

        return new CampusRoomTexture(resource, hasAlpha);
    }
}