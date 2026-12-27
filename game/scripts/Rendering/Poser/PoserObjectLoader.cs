using AAReborn.Formats.Original.Models;
using AAReborn.Storage.Poser;
using Godot;
using static AAReborn.Storage.Poser.PoserObjectSource;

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
                Node3D imported = PoserGlbObject.Import(bytes, asset.Reference, asset.ResolveGlbDependency, PoserMotion.PreserveJointNames) ?? throw new InvalidDataException($"'{asset.Name}' is not a readable GLB with mesh geometry.");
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

    internal static string DisplayFileName(Node3D? root, string path) => root?.HasMeta(SourceName) == true ? root.GetMeta(SourceName).AsString() : Path.GetFileName(path);

    internal static bool IsReplacement(Node3D? root, string source) => root is not null ? root.HasMeta(ReplacementFrame) : Path.GetExtension(source).Equals(".xxo", StringComparison.OrdinalIgnoreCase);

    internal static string MaterialNotice(Node3D root) => root.HasMeta(MissingMaterials) ? root.GetMeta(MissingMaterials).AsString() : "";

    private static Node3D LoadNative(XxFrame frame, XxModel? model, PoserAssetSource source, PoserAssetSource? host)
    {
        var missing = new SortedSet<int>();

        Node3D root = PoserXxObject.CreateNative(frame, new PoserXxObject.NativeMaterials(model)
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
}