using System.Buffers.Binary;
using Godot;

internal readonly record struct CampusRoomTexture(ImageTexture? Texture, bool HasAlpha);

internal sealed class CampusRoomGeometry(XxModel model, Texture2D? additive,
    Func<XxFrame, XxSurface, XxMaterial, Texture2D?, Material>? materialFactory = null)
{
    private const int BlendModeShift = 2;
    private const int BlendModeMask = 7;
    private const int AlphaBlendMode = 3;
    private const int DisableAlphaDepthWriteFlag = 0x80;
    private const int BitmapMinimumHeaderLength = 54;
    private const int BitmapDibHeaderOffset = 14;
    private const int BitmapInfoHeaderLength = 40;
    private readonly Dictionary<(int, bool, bool, bool), Material> _materials = [];
    private readonly Dictionary<string, CampusRoomTexture> _textures = new(StringComparer.OrdinalIgnoreCase);

    internal Node3D Build()
    {
        return BuildBranch(model.Root, true);
    }

    private Node3D BuildBranch(XxFrame frame, bool attachmentRoot = false)
    {
        var mesh = new ArrayMesh();
        foreach (var surface in frame.Surfaces)
        {
            if (surface.Vertices.Length == 0 || surface.Indices.Length == 0 || surface.MaterialIndex < 0)
            {
                continue;
            }

            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = surface.Vertices.Select(
                vertex => vertex.Position).ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = surface.Vertices.Select(
                vertex => vertex.Normal.Normalized()).ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = surface.Vertices.Select(
                vertex => vertex.Uv).ToArray();
            arrays[(int)Mesh.ArrayType.Index] = surface.Indices;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            int surfaceIndex = mesh.GetSurfaceCount() - 1;
            var material = ReadMaterial(frame, surface);
            mesh.SurfaceSetMaterial(surfaceIndex, material);
        }
        Node3D frameNode = mesh.GetSurfaceCount() > 0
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
            foreach (var childFrame in frame.Children)
                frameNode.AddChild(BuildBranch(childFrame));

            return frameNode;
        }
        catch
        {
            frameNode.Free();
            throw;
        }
    }

    private Material ReadMaterial(XxFrame frame, XxSurface surface)
    {
        var native = model.Materials[surface.MaterialIndex];
        var (texture, hasAlpha) = ReadTexture(native.Texture);
        // A supplied renderer may consume additional per-surface fields (blend,
        // cutoff and shadow parameters). Do not alias those through the room cache.
        if (materialFactory is not null)
        {
            var custom = materialFactory(
                frame,
                surface,
                native,
                texture);
            custom.ResourceName = native.Name;

            return custom;
        }
        bool alphaBlend = ((surface.Flags >> BlendModeShift) & BlendModeMask) == AlphaBlendMode;
        bool alphaDepthWrite = alphaBlend && (surface.Flags & DisableAlphaDepthWriteFlag) == 0;
        var materialCacheKey = (surface.MaterialIndex, surface.TwoSided, alphaBlend, alphaDepthWrite);
        if (_materials.TryGetValue(materialCacheKey, out var material))
        {
            return material;
        }

        if (additive is not null && texture is not null && !alphaBlend && !surface.TwoSided && !hasAlpha)
        {
            var lit = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://game/shaders/room_additive.gdshader")
            };
            lit.SetShaderParameter("room_texture", texture);
            lit.SetShaderParameter("light_overlay", additive);
            material = lit;
        }
        else
        {
            material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
                Transparency = alphaBlend ? BaseMaterial3D.TransparencyEnum.Alpha
                    : hasAlpha ? BaseMaterial3D.TransparencyEnum.AlphaScissor : BaseMaterial3D.TransparencyEnum.Disabled,
                DepthDrawMode = alphaDepthWrite ? BaseMaterial3D.DepthDrawModeEnum.Always : BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
                AlbedoTexture = texture,
                AlbedoColor = texture is null ? new Color(native.Color.R, native.Color.G, native.Color.B) : Colors.White,
            };
        }
        material.ResourceName = native.Name;
        _materials.Add(materialCacheKey, material);

        return material;
    }

    internal CampusRoomTexture ReadTexture(string name)
    {
        if (name.Length == 0 || !model.Textures.TryGetValue(name, out var textureBytes))
        {
            return new(null, false);
        }

        if (_textures.TryGetValue(name, out var texture))
        {
            return texture;
        }

        string extension = CharacterTextureFormat.Extension(name, textureBytes);
        if (extension == ".bmp" && textureBytes.Length >= BitmapMinimumHeaderLength && textureBytes[0] == 0 && textureBytes[1] == 0)
        {
            var dibHeader = textureBytes.AsSpan(BitmapDibHeaderOffset);
            if (BinaryPrimitives.ReadUInt32LittleEndian(dibHeader) == BitmapInfoHeaderLength)
            {
                textureBytes = (byte[])textureBytes.Clone();
                textureBytes[0] = (byte)'B';
                textureBytes[1] = (byte)'M';
            }
        }
        using var image = new Image();
        var decodeResult = extension switch
        {
            ".bmp" => CharacterBitmap.Load(image, textureBytes),
            ".tga" => image.LoadTgaFromBuffer(textureBytes),
            ".png" => image.LoadPngFromBuffer(textureBytes),
            ".dds" => image.LoadDdsFromBuffer(textureBytes),
            _ => Error.FileUnrecognized,
        };
        if (decodeResult != Error.Ok)
        {
            string textureDecodeFailureMessage = $"Could not decode embedded room texture {name} ({decodeResult}).";
            throw new InvalidDataException(textureDecodeFailureMessage);
        }

        bool hasAlpha = image.DetectAlpha() != Image.AlphaMode.None;
        if (!image.HasMipmaps() && !image.IsCompressed())
        {
            image.GenerateMipmaps();
        }

        var resource = ImageTexture.CreateFromImage(image);
        texture = new(resource, hasAlpha);
        texture.Texture!.ResourceName = name;
        _textures.Add(name, texture);

        return texture;
    }
}
