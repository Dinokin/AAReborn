using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal static class AccessoryAssets
{
    private const string PiercingsDirectory = "override/meshes/face/FaceParts/Ears/piercings/normal ears/";
    private const int JewelryMaterialSlot = 16;
    private const int TriangleIndexCount = 3;
    private static readonly Dictionary<int, Transform3D> NoBones = [];
    internal static readonly StringName DyeSlots = "accessory_dye_slots";
    internal static readonly StringName DyeSlot = "accessory_dye_slot";
    internal sealed record NativeMaterials(XxModel? Model, Func<string, AssetFile?>? FindTexture = null, List<TextureDependency>? Dependencies = null)
    {
        internal Func<string, byte[]?>? ReadMissingTexture { get; init; }
        internal SortedSet<int>? MissingSlots { get; init; }
    }

    internal sealed record TextureDependency(string Texture, string? Replacement, string Checksum)
    {
        internal static TextureDependency From(string texture, AssetFile? replacement)
        {
            return new(texture, replacement?.Name, CreatorAssetDependency.Hash(replacement?.Bytes));
        }
    }

    internal static Vector3? EarPosition(string source)
    {
        string path = source.Replace('\\', '/');
        if (path.Equals(PiercingsDirectory + "hoops.xxo", StringComparison.OrdinalIgnoreCase))
            return new(0.7012341f, 0.4325657f, -0.4100309f);
        if (path.Equals(PiercingsDirectory + "studs.xxo", StringComparison.OrdinalIgnoreCase))
            return new(0.6913297f, 0.41335982f, -0.3968073f);

        return null;
    }

    internal static PackedScene? Load(string source, CardModelOverrides? overrides)
    {
        return ReadSource(source, overrides) is { } bytes ? Load(source, overrides, bytes, null) : null;
    }

    internal static byte[]? ReadSource(string source, CardModelOverrides? overrides)
    {
        if (!AccessoryCatalog.IsSupportedSource(source))
            return null;
        try
        {
            byte[]? bytes = overrides is null ? Assets.Instance.ReadDataFile(source, optional: true) : overrides.ReadLooseAsset(source, optional: true);
            if (bytes is not null)
                return bytes;

            if (AccessoryCatalog.ArchiveSource(source) is { } archive)
                return AccessoryCatalog.ReadArchive(archive, overrides);

            Assets.Instance.ReportMissingAsset(source);

            return null;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static PackedScene? Load(string source, CardModelOverrides? overrides, byte[] bytes, List<TextureDependency>? dependencies)
    {
        Node3D? root = null;
        try
        {
            string filename = Path.GetFileName(source);
            switch (Path.GetExtension(filename).ToLowerInvariant())
            {
                case ".xxo":
                    var frame = XxModel.DecodeReplacementFrame(bytes, filename);
                    root = EarPosition(source) is { } ear ? CreateJewelry(frame, ear) : CreateNative(frame, new(null));
                    break;
                case ".xx":
                    var model = XxModel.DecodeNative(bytes, filename);
                    model.ValidateMaterialIndices();
                    var rootFrame = AccessoryCatalog.ArchiveSource(source) is { } packed
                        ? CharacterModel.Attachment(model, packed.Anchor)
                        : model.Root;
                    root = CreateNative(rootFrame, new(model, overrides is null ? null : overrides.FindTexture, dependencies));
                    break;
                case ".glb":
                    root = AccessoryGlb.Import(bytes);
                    break;
                default:
                    return null;
            }

            if (root is null)
                return null;

            var scene = new PackedScene();
            if (scene.Pack(root) == Error.Ok)
            {
                if (root.HasMeta(DyeSlots))
                    scene.SetMeta(DyeSlots, root.GetMeta(DyeSlots));
                return scene;
            }

            scene.Dispose();
            return null;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            root?.Free();
        }
    }

    private static MeshInstance3D? CreateJewelry(XxFrame root, Vector3 earPosition)
    {
        // These two XXOs replace both ears. Their jewelry uses the host's slot 16 in A00_O_mimiL space.
        foreach (var ear in root.Children)
        {
            if (ear.Name != "A00_O_mimiL")
                continue;

            foreach (var surface in ear.Surfaces)
            {
                if (surface.MaterialIndex != JewelryMaterialSlot || surface.Indices.Length == 0)
                    continue;

                var material = new StandardMaterial3D
                {
                    DisableReceiveShadows = !(ear.ShadowReceiver && surface.ShadowReceiver),
                    AlbedoColor = Colors.Silver,
                    EmissionEnabled = true,
                    Emission = new Color(0.42f, 0.43f, 0.46f),
                    Metallic = 0.45f,
                    Roughness = 0.28f,
                };
                var mesh = new ArrayMesh();
                AddNativeSurface(mesh, surface, new(Basis.Identity, -earPosition), material);

                return NativeMesh(mesh, ear);
            }
        }

        return null;
    }

    internal static Node3D? CreateNative(XxFrame rootFrame, NativeMaterials materials)
    {
        var root = new Node3D();
        var textures = new Dictionary<string, ImageTexture?>(StringComparer.OrdinalIgnoreCase);
        Godot.Collections.Dictionary<int, Color>? slots = null;
        bool hasMesh = false;
        try
        {
            AddFrame(root, rootFrame);
            if (hasMesh)
            {
                if (slots is not null)
                    root.SetMeta(DyeSlots, slots);
                return root;
            }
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
            {
                foreach (var surface in frame.Surfaces)
                {
                    if (!IsVisibleSurface(surface))
                        continue;

                    mesh ??= new ArrayMesh();
                    var material = new StandardMaterial3D { DisableReceiveShadows = !(frame.ShadowReceiver && surface.ShadowReceiver) };
                    if (materials.Model is { } model && surface.MaterialIndex < model.Materials.Length)
                    {
                        var native = model.Materials[surface.MaterialIndex];
                        material.ResourceName = native.Name;
                        material.AlbedoColor = native.Color;
                        if (NativeDyeSlot(native.Name) is { } slot)
                        {
                            slots ??= new();
                            slots.TryAdd((int)slot, native.Color);
                            material.SetMeta(DyeSlot, (int)slot);
                        }
                        material.AlbedoTexture = Texture(native.Texture);
                        material.EmissionEnabled = native.Emissive.R != 0 || native.Emissive.G != 0 || native.Emissive.B != 0;
                        material.Emission = native.Emissive;
                        ApplyBlend(material, surface);
                    }
                    else
                    {
                        materials.MissingSlots?.Add(surface.MaterialIndex);
                    }
                    AddNativeSurface(mesh, surface, Transform3D.Identity, material);
                }
            }

            Node3D node = mesh is null ? new Node3D() : NativeMesh(mesh, frame);
            hasMesh |= mesh is not null;
            parent.AddChild(node);
            node.Owner = root;
            node.Transform = frame.Transform;
            if (frame.Name.Length != 0)
                node.Name = frame.Name;
            foreach (var child in frame.Children)
                AddFrame(node, child);
        }

        ImageTexture? Texture(string name)
        {
            if (name.Length == 0)
                return null;
            if (textures.TryGetValue(name, out var texture))
                return texture;

            var replacement = materials.FindTexture?.Invoke(name);
            materials.Dependencies?.Add(TextureDependency.From(name, replacement));
            byte[]? bytes = replacement?.Bytes ?? materials.Model!.Textures.GetValueOrDefault(name) ?? materials.ReadMissingTexture?.Invoke(name);
            if (bytes is not null)
            {
                using var image = CharacterTextureFormat.DecodeImage(replacement?.Name ?? name, bytes, normalizeDds: true);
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

    internal static bool IsVisibleSurface(XxSurface surface)
    {
        return !surface.Disabled && surface.MaterialIndex >= 0 && surface.Indices.Length != 0 && surface.Vertices.Length != 0;
    }

    private static AccessoryDyeSlot? NativeDyeSlot(string material)
    {
        int separator = material.IndexOf("_M_", StringComparison.Ordinal);
        if (separator < 0)
            return null;

        string part = material[(separator + 3)..];
        if (part == "kami")
            return AccessoryDyeSlot.Hair;
        if (part == "megane_00" && material.StartsWith("AS00_", StringComparison.Ordinal))
            return AccessoryDyeSlot.Glasses;

        int garment = CharacterModel.OutfitColor(part);
        return garment >= 0 ? (AccessoryDyeSlot)garment : null;
    }

    private static MeshInstance3D NativeMesh(ArrayMesh mesh, XxFrame frame)
    {
        return new MeshInstance3D
        {
            Mesh = mesh,
            CastShadow = frame.CastsShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
        };
    }

    private static void AddNativeSurface(ArrayMesh mesh, XxSurface surface, Transform3D transform, StandardMaterial3D material)
    {
        // XX triangles face the opposite way in Godot. Front culling alone makes standard materials light their outward normals as back faces.
        var indices = surface.Indices;
        for (int i = 0; i < indices.Length; i += TriangleIndexCount)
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
            _ => BaseMaterial3D.BlendModeEnum.Mix,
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
}
