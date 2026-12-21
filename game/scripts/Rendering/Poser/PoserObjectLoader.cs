using System.Buffers.Binary;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Original.Models;
using AAReborn.Poser;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal static class PoserObjectLoader
{
    private static readonly StringName MissingMaterials = "poser_missing_materials";
    private static readonly StringName SourceName = "poser_source_name";
    private static readonly StringName ReplacementFrame = "poser_replacement_frame";

    internal static Node3D Load(string source, string? hostSource)
    {
        using var asset = new PoserAssetSource(source);
        ObjectFormat? format = NamedFormat(asset);
        byte[] bytes = asset.Read();
        Node3D root;

        switch (format ?? DetectFormat(bytes))
        {
            case ObjectFormat.Glb:
                Node3D imported = AccessoryGlb.Import(bytes, asset.Reference, asset.ResolveGlbDependency, PoserMotion.PreserveJointNames) ?? throw new InvalidDataException($"'{asset.Name}' is not a readable GLB with mesh geometry.");
                root = new Node3D();
                root.AddChild(imported);

                break;
            case ObjectFormat.Model:
                XxModel model = ReadModel(asset.Name, bytes);
                root = LoadNative(model.Root, model, asset, null);

                break;
            case ObjectFormat.ReplacementFrame:
                XxFrame frame = XxModel.DecodeReplacementFrame(bytes, asset.Name);

                using (PoserAssetSource? host = string.IsNullOrEmpty(hostSource) ? null : new PoserAssetSource(hostSource))
                {
                    root = LoadNative(frame, host is null ? null : ReadModel(host.Name, host.Read()), asset, host);
                }

                root.SetMeta(ReplacementFrame, true);

                break;
            default:
                throw new InvalidDataException("Unknown object format.");
        }

        root.SetMeta(SourceName, asset.Name);

        return root;
    }

    private static ObjectFormat? NamedFormat(PoserAssetSource source)
    {
        return Path.GetExtension(source.Name).ToLowerInvariant() switch
        {
            ".glb" => ObjectFormat.Glb,
            ".xx" => ObjectFormat.Model,
            ".xxo" => ObjectFormat.ReplacementFrame,
            _ when PoserItem.IsDocumentSource(source.Reference) => null,
            var extension => throw new InvalidDataException($"Unsupported object format '{extension}'. Choose an XX, XXO, or GLB file.")
        };
    }

    private static ObjectFormat DetectFormat(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("glTF"u8))
            return ObjectFormat.Glb;

        if (bytes.Length >= 5 && bytes[4] == 0 && BinaryPrimitives.ReadInt32LittleEndian(bytes) is 1 or >= 5 and <= 8)
            return ObjectFormat.Model;

        return ObjectFormat.ReplacementFrame;
    }

    internal static string CollectDependencies(PoserAssetSource source, byte[] bytes, PoserAssetSource? host, Action<PoserAssetSource, string> addSibling)
    {
        ObjectFormat format = NamedFormat(source) ?? DetectFormat(bytes);
        var seen = new HashSet<string>(format == ObjectFormat.Glb ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        XxModel model;
        XxFrame root;

        switch (format)
        {
            case ObjectFormat.Glb:
                if (AccessoryGlb.ReadDocument(bytes, CollectGlbSibling).IsEmpty)
                    throw new InvalidDataException($"'{source.Name}' is not a readable GLB.");

                return ".glb";
            case ObjectFormat.Model:
                model = ReadModel(source.Name, bytes);
                root = model.Root;
                host = null;

                break;
            case ObjectFormat.ReplacementFrame:
                if (host is null)
                    return ".xxo";

                model = ReadModel(host.Name, host.Read());
                root = XxModel.DecodeReplacementFrame(bytes, source.Name);

                break;
            default:
                throw new InvalidDataException("Unknown object format.");
        }

        CollectTextures(root);

        return format == ObjectFormat.Model ? ".xx" : ".xxo";

        void CollectGlbSibling(string relative)
        {
            if (seen.Add(relative))
            {
                if (!source.HasSibling(relative))
                    throw new FileNotFoundException($"Missing GLB dependency '{relative}' in '{source.Name}'.", relative);

                addSibling(source, relative);
            }
        }

        void CollectTextures(XxFrame frame)
        {
            if (!frame.Hidden)
                foreach (XxSurface surface in frame.Surfaces)
                {
                    if (!AccessoryAssets.IsVisibleSurface(surface) || surface.MaterialIndex >= model.Materials.Length)
                        continue;

                    string texture = model.Materials[surface.MaterialIndex].Texture;

                    if (texture.Length != 0 && seen.Add(texture) && !model.Textures.ContainsKey(texture))
                        ReadNativeSibling(source, host, texture, addSibling);
                }

            foreach (XxFrame child in frame.Children)
                CollectTextures(child);
        }
    }

    internal static string DisplayFileName(Node3D? root, string path) => root?.HasMeta(SourceName) == true ? root.GetMeta(SourceName).AsString() : Path.GetFileName(path);

    internal static bool IsReplacement(Node3D? root, string source) => root is not null ? root.HasMeta(ReplacementFrame) : Path.GetExtension(source).Equals(".xxo", StringComparison.OrdinalIgnoreCase);

    internal static string MaterialNotice(Node3D root) => root.HasMeta(MissingMaterials) ? root.GetMeta(MissingMaterials).AsString() : "";

    private static XxModel ReadModel(string name, byte[] bytes)
    {
        var model = XxModel.DecodeNative(bytes, name);
        model.ValidateMaterialIndices();

        return model;
    }

    private static Node3D LoadNative(XxFrame frame, XxModel? model, PoserAssetSource source, PoserAssetSource? host)
    {
        var missing = new SortedSet<int>();

        Node3D root = AccessoryAssets.CreateNative(frame, new AccessoryAssets.NativeMaterials(model)
            {
                ReadMissingTexture = ReadMissingTexture,
                MissingSlots = missing
            }) ??
            throw new InvalidDataException($"'{source.Name}' contains no visible mesh geometry.");

        if (missing.Count != 0)
            root.SetMeta(MissingMaterials, $"Unresolved material slots: {string.Join(", ", missing)}. Choose a host XX to supply their materials.");

        return root;

        byte[]? ReadMissingTexture(string name) => ReadNativeSibling(source, host, name, null);
    }

    private static byte[]? ReadNativeSibling(PoserAssetSource source, PoserAssetSource? host, string name, Action<PoserAssetSource, string>? addSibling)
    {
        string relative = name.Replace('\\', '/');

        if (Path.IsPathRooted(relative))
            return null;

        PoserAssetSource? owner = source.HasSibling(relative) ? source : host?.HasSibling(relative) == true ? host : null;

        if (owner is not null)
        {
            if (addSibling is not null)
            {
                addSibling(owner, relative);

                return null;
            }

            using Stream input = owner.OpenSibling(relative);

            if (input.Length > Array.MaxLength)
                throw new IOException("The file is too large to read into memory.");

            byte[] texture = GC.AllocateUninitializedArray<byte>((int)input.Length);
            input.ReadExactly(texture);

            return texture;
        }

        if (addSibling is not null || source.Virtual || host?.Virtual == true)
            throw new FileNotFoundException($"Cannot access native texture '{name}' beside '{host?.Name ?? source.Name}'.", name);

        return null;
    }

    private enum ObjectFormat
    {
        Glb,
        Model,
        ReplacementFrame
    }
}