using System.Buffers.Binary;
using Godot;

internal sealed class CampusRoomGeometry(XxModel model, Texture2D? additive,
    Func<XxFrame, XxSurface, XxMaterial, Texture2D?, Material>? materialFactory = null)
{
    private readonly Dictionary<(int, bool, bool, bool), Material> _materials = [];
    private readonly Dictionary<string, (ImageTexture, bool)> _textures = new(StringComparer.OrdinalIgnoreCase);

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
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, ReadMaterial(frame, surface));
        }
        Node3D node = mesh.GetSurfaceCount() > 0
            ? new MeshInstance3D
            {
                Mesh = mesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            }
            : new Node3D();
        if (!string.IsNullOrEmpty(frame.Name))
        {
            node.Name = frame.Name;
        }

        node.Transform = attachmentRoot ? Transform3D.Identity : frame.Transform;
        foreach (var child in frame.Children)
        {
            node.AddChild(BuildBranch(child));
        }

        return node;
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
        bool alphaBlend = ((surface.Flags >> 2) & 7) == 3;
        bool alphaDepthWrite = alphaBlend && (surface.Flags & 0x80) == 0;
        var key = (surface.MaterialIndex, surface.TwoSided, alphaBlend, alphaDepthWrite);
        if (_materials.TryGetValue(key, out var material))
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
        _materials.Add(key, material);

        return material;
    }

    private (ImageTexture?, bool) ReadTexture(string name)
    {
        if (name.Length == 0 || !model.Textures.TryGetValue(name, out var bytes))
        {
            return (null, false);
        }

        if (_textures.TryGetValue(name, out var texture))
        {
            return texture;
        }

        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension == ".bmp" && bytes.Length >= 54 && bytes[0] == 0 && bytes[1] == 0 &&
            BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(14)) == 40)
        {
            bytes = (byte[])bytes.Clone();
            bytes[0] = (byte)'B';
            bytes[1] = (byte)'M';
        }
        using var image = new Image();
        var result = extension switch
        {
            ".bmp" => CharacterBitmap.Load(image, bytes),
            ".tga" => image.LoadTgaFromBuffer(bytes),
            ".png" => image.LoadPngFromBuffer(bytes),
            ".dds" => image.LoadDdsFromBuffer(bytes),
            _ => Error.FileUnrecognized,
        };
        if (result != Error.Ok)
        {
            throw new InvalidDataException($"Could not decode embedded room texture {name} ({result}).");
        }

        bool hasAlpha = image.DetectAlpha() != Image.AlphaMode.None;
        if (!image.HasMipmaps() && !image.IsCompressed())
        {
            image.GenerateMipmaps();
        }

        texture = (ImageTexture.CreateFromImage(image), hasAlpha);
        texture.Item1.ResourceName = name;
        _textures.Add(name, texture);

        return texture;
    }
}
