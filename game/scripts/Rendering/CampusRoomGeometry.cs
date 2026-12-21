using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using AAReborn.Ui;
using Godot;
using Array = Godot.Collections.Array;

namespace AAReborn.Rendering;

internal readonly record struct CampusRoomTexture(ImageTexture? Texture, bool HasAlpha);

internal sealed class CampusRoomGeometry(XxModel model, Texture2D? additive, Func<XxFrame, XxSurface, XxMaterial, Texture2D?, Material>? materialFactory = null)
{
    private const int BlendModeShift = 2;
    private const int BlendModeMask = 7;
    private const int AlphaBlendMode = 3;
    private const int DisableAlphaDepthWriteFlag = 0x80;
    private readonly Dictionary<(int, bool, bool, bool), Material> _materials = [];
    private readonly Dictionary<string, CampusRoomTexture> _textures = new(StringComparer.OrdinalIgnoreCase);

    internal Rect2 ArtworkFrame { get; init; }
    internal float ArtworkWidth { get; init; }

    internal Node3D Build() => BuildBranch(model.Root, true);

    private Node3D BuildBranch(XxFrame frame, bool attachmentRoot = false)
    {
        ArrayMesh? mesh = null;

        foreach (XxSurface surface in frame.Surfaces)
        {
            if (surface.Vertices.Length == 0 || surface.Indices.Length == 0 || surface.MaterialIndex < 0)
                continue;

            mesh ??= new ArrayMesh();
            using var arrays = new Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            var positions = new Vector3[surface.Vertices.Length];
            var normals = new Vector3[positions.Length];
            var uvs = new Vector2[positions.Length];

            for (var index = 0; index < positions.Length; index++)
            {
                XxVertex vertex = surface.Vertices[index];
                positions[index] = vertex.Position;
                normals[index] = vertex.Normal.Normalized();
                uvs[index] = vertex.Uv;
            }

            if (ArtworkFrame.Size.X > OriginalCampusRooms.FrameSize.X && frame.Name == "MP12_O_00")
                ExtendLanding(positions);

            using Variant vertices = positions;
            using Variant directions = normals;
            using Variant coordinates = uvs;
            using Variant indices = surface.Indices;
            arrays[(int)Mesh.ArrayType.Vertex] = vertices;
            arrays[(int)Mesh.ArrayType.Normal] = directions;
            arrays[(int)Mesh.ArrayType.TexUV] = coordinates;
            arrays[(int)Mesh.ArrayType.Index] = indices;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            int surfaceIndex = mesh.GetSurfaceCount() - 1;
            Material material = ReadMaterial(frame, surface);
            mesh.SurfaceSetMaterial(surfaceIndex, material);
        }

        Node3D frameNode = mesh is not null && mesh.GetSurfaceCount() > 0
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

            frameNode.Transform = attachmentRoot ? Transform3D.Identity : frame.Transform;

            foreach (XxFrame childFrame in frame.Children)
                frameNode.AddChild(BuildBranch(childFrame));

            return frameNode;
        }
        catch
        {
            frameNode.Free();

            throw;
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

    internal Material ReadMaterial(XxFrame frame, XxSurface surface)
    {
        XxMaterial native = model.Materials[surface.MaterialIndex];

        // A supplied renderer may consume additional per-surface fields (blend,
        // cutoff and shadow parameters). Do not alias those through the room cache.
        if (materialFactory is not null)
        {
            Material custom = materialFactory(frame, surface, native, ReadTexture(native.Texture).Texture);
            custom.ResourceName = native.Name;

            return custom;
        }

        bool alphaBlend = ((surface.Flags >> BlendModeShift) & BlendModeMask) == AlphaBlendMode;
        bool alphaDepthWrite = alphaBlend && (surface.Flags & DisableAlphaDepthWriteFlag) == 0;
        (int MaterialIndex, bool TwoSided, bool alphaBlend, bool alphaDepthWrite) materialCacheKey = (surface.MaterialIndex, surface.TwoSided, alphaBlend, alphaDepthWrite);

        if (_materials.TryGetValue(materialCacheKey, out Material? material))
            return material;

        (ImageTexture? texture, bool hasAlpha) = ReadTexture(native.Texture);

        if (additive is not null && texture is not null && !alphaBlend && !surface.TwoSided && !hasAlpha)
        {
            var lit = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://game/shaders/room_additive.gdshader")
            };

            lit.SetShaderParameter("room_texture", texture);
            lit.SetShaderParameter("light_overlay", additive);

            if (ArtworkWidth > OriginalCampusRooms.FrameSize.X)
                lit.SetShaderParameter("cover_aspects", new Vector2(ArtworkWidth / OriginalCampusRooms.FrameSize.Y, UiLayout.MaximumCoverAspect));

            lit.SetShaderParameter("overlay_center", ArtworkFrame.GetCenter());
            lit.SetShaderParameter("overlay_scale", ArtworkFrame.Size / OriginalCampusRooms.FrameSize);
            material = lit;
        }
        else
        {
            material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
                Transparency = alphaBlend ? BaseMaterial3D.TransparencyEnum.Alpha : hasAlpha ? BaseMaterial3D.TransparencyEnum.AlphaScissor : BaseMaterial3D.TransparencyEnum.Disabled,
                DepthDrawMode = alphaDepthWrite ? BaseMaterial3D.DepthDrawModeEnum.Always : BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
                AlbedoTexture = texture,
                AlbedoColor = texture is null ? new Color(native.Color.R, native.Color.G, native.Color.B) : Colors.White
            };
        }

        material.ResourceName = native.Name;
        _materials.Add(materialCacheKey, material);

        return material;
    }

    internal CampusRoomTexture ReadTexture(string name)
    {
        if (name.Length == 0 || !model.Textures.TryGetValue(name, out byte[]? textureBytes))
            return new CampusRoomTexture(null, false);

        if (_textures.TryGetValue(name, out CampusRoomTexture texture))
            return texture;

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

        bool hasAlpha = image.DetectAlpha() != Image.AlphaMode.None;

        if (!image.HasMipmaps() && !image.IsCompressed())
            image.GenerateMipmaps();

        var resource = ImageTexture.CreateFromImage(image);
        texture = new CampusRoomTexture(resource, hasAlpha);
        texture.Texture!.ResourceName = name;
        _textures.Add(name, texture);

        return texture;
    }
}