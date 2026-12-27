using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using AAReborn.Rendering.Characters;
using Godot;

namespace AAReborn.Rendering.Poser;

internal static class PoserXxObject
{
    private const int TriangleIndexCount = 3;
    private static readonly Dictionary<int, Transform3D> NoBones = [];

    internal static Node3D? CreateNative(XxFrame rootFrame, NativeMaterials materials)
    {
        var root = new Node3D();
        var textures = new Dictionary<string, ImageTexture?>(StringComparer.OrdinalIgnoreCase);
        var sharedMaterials = new Dictionary<MaterialKey, StandardMaterial3D>();
        var hasMesh = false;

        try
        {
            AddFrame(root, rootFrame);

            if (hasMesh)
                return root;
        }
        catch
        {
            root.Free();

            throw;
        }

        root.Free();

        return null;

        void AddFrame(Node3D parent, XxFrame frame)
        {
            ArrayMesh? mesh = null;

            if (!frame.Hidden)
                foreach (XxSurface surface in frame.Surfaces)
                {
                    if (!IsVisibleSurface(surface))
                        continue;

                    mesh ??= new ArrayMesh();

                    bool receive = frame.ShadowReceiver && surface.ShadowReceiver;
                    var key = new MaterialKey(surface.MaterialIndex, surface.Flags, surface.AlphaCutoff, surface.TwoSided, receive);

                    if (sharedMaterials.TryGetValue(key, out StandardMaterial3D? material))
                    {
                        AddNativeSurface(mesh, surface, Transform3D.Identity, material);

                        continue;
                    }

                    material = new StandardMaterial3D
                    {
                        DisableReceiveShadows = !receive
                    };

                    if (materials.Model is { } model && surface.MaterialIndex < model.Materials.Length)
                    {
                        XxMaterial native = model.Materials[surface.MaterialIndex];
                        material.ResourceName = native.Name;
                        material.AlbedoColor = native.Color;
                        material.AlbedoTexture = Texture(native.Texture);
                        material.EmissionEnabled = native.Emissive.R != 0 || native.Emissive.G != 0 || native.Emissive.B != 0;
                        material.Emission = native.Emissive;
                        ApplyBlend(material, surface);
                    }
                    else
                    {
                        materials.MissingSlots?.Add(surface.MaterialIndex);
                    }

                    sharedMaterials.Add(key, material);
                    AddNativeSurface(mesh, surface, Transform3D.Identity, material);
                }

            Node3D node = mesh is null ? new Node3D() : NativeMesh(mesh, frame);
            hasMesh |= mesh is not null;
            parent.AddChild(node);
            node.Owner = root;
            node.Transform = frame.Transform;

            if (frame.Name.Length != 0)
                node.Name = frame.Name;

            foreach (XxFrame child in frame.Children)
                AddFrame(node, child);
        }

        ImageTexture? Texture(string name)
        {
            if (name.Length == 0)
                return null;

            if (textures.TryGetValue(name, out ImageTexture? texture))
                return texture;

            byte[]? bytes = materials.Model.Textures.GetValueOrDefault(name) ?? materials.ReadMissingTexture?.Invoke(name);

            if (bytes is not null)
            {
                using Image? image = CharacterTextureFormat.DecodeImage(name, bytes, true);

                if (image is not null)
                {
                    if (!image.HasMipmaps() && !image.IsCompressed())
                        image.GenerateMipmaps();

                    texture = ImageTexture.CreateFromImage(image);
                }
            }

            textures.Add(name, texture);

            return texture;
        }
    }

    internal static bool IsVisibleSurface(XxSurface surface) => !surface.Disabled && surface.MaterialIndex >= 0 && surface.Indices.Length != 0 && surface.Vertices.Length != 0;

    private static MeshInstance3D NativeMesh(ArrayMesh mesh, XxFrame frame) => new()
    {
        Mesh = mesh,
        CastShadow = frame.CastsShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
    };

    private static void AddNativeSurface(ArrayMesh mesh, XxSurface surface, Transform3D transform, StandardMaterial3D material)
    {
        // XX triangles face the opposite way in Godot. Front culling alone makes standard materials light their outward normals as back faces.
        int[] indices = surface.Indices;

        for (var i = 0; i < indices.Length; i += TriangleIndexCount)
            (indices[i], indices[i + 1]) = (indices[i + 1], indices[i]);

        material.CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back;
        CharacterModel.AddSurface(mesh, surface, NoBones, transform, material, null, 0, null, null, Transform3D.Identity);
    }

    private static void ApplyBlend(StandardMaterial3D material, XxSurface surface)
    {
        const int blendMask = 0x1c;
        const int additive = 0x04;
        const int multiply = 0x08;
        const int alpha = 0x0c;
        int blend = surface.Flags & blendMask;

        material.BlendMode = blend switch
        {
            additive => BaseMaterial3D.BlendModeEnum.Add,
            multiply => BaseMaterial3D.BlendModeEnum.Mul,
            _ => BaseMaterial3D.BlendModeEnum.Mix
        };

        if (blend is additive or multiply or alpha || material.AlbedoColor.A < 1f)
        {
            material.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        }
        else if (surface.AlphaCutoff != 0)
        {
            material.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
            material.AlphaScissorThreshold = surface.AlphaCutoff / (float)byte.MaxValue;
        }
    }

    private readonly record struct MaterialKey(int Index, int Flags, int Cutoff, bool TwoSided, bool Receive);

    internal sealed record NativeMaterials(XxModel? Model)
    {
        internal Func<string, byte[]?>? ReadMissingTexture { get; init; }
        internal SortedSet<int>? MissingSlots { get; init; }
    }
}