using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Original.Models;
using AAReborn.Poser;
using AAReborn.Storage.Poser;
using Godot;
using System.Buffers.Binary;

namespace AAReborn.Rendering.Poser;

internal static class PoserObjectLoader
{
    private static readonly StringName MissingMaterials = "poser_missing_materials";
    private static readonly StringName SourceName = "poser_source_name";
    private static readonly StringName HostName = "poser_host_name";
    private static readonly StringName ReplacementFrame = "poser_replacement_frame";

    internal static Node3D Load(string source, string? hostSource)
    {
        using var asset = new PoserAssetSource(source);
        string extension = Path.GetExtension(asset.Name).ToLowerInvariant();
        if (extension is not (".glb" or ".xx" or ".xxo") && !PoserItem.IsDocumentSource(source))
            throw new InvalidDataException($"Unsupported object format '{extension}'. Choose an XX, XXO, or GLB file.");
        var bytes = asset.Read();
        if (extension is not (".glb" or ".xx" or ".xxo"))
            extension = DetectExtension(bytes);
        Node3D root;
        switch (extension)
        {
            case ".glb":
                var imported = AccessoryGlb.Import(bytes, asset.Reference, asset.Virtual ? asset.StageDependency : null)
                    ?? throw new InvalidDataException($"'{asset.Name}' is not a readable GLB with mesh geometry.");
                root = new Node3D();
                root.AddChild(imported);
                break;
            case ".xx":
                var model = ReadModel(asset.Name, bytes);
                root = LoadNative(model.Root, model, asset, null);
                break;
            case ".xxo":
                var frame = XxModel.DecodeReplacementFrame(bytes, asset.Name);
                using (var host = string.IsNullOrEmpty(hostSource) ? null : new PoserAssetSource(hostSource))
                {
                    root = LoadNative(frame, host is null ? null : ReadModel(host.Name, host.Read()), asset, host);
                    if (host is not null)
                        root.SetMeta(HostName, host.Name);
                }
                root.SetMeta(ReplacementFrame, true);
                break;
            default:
                throw new InvalidDataException("Unknown object format.");
        }

        root.SetMeta(SourceName, asset.Name);
        return root;
    }

    private static string DetectExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("glTF"u8))
            return ".glb";
        if (bytes.Length >= 5 && bytes[4] == 0 && BinaryPrimitives.ReadInt32LittleEndian(bytes) is 1 or >= 5 and <= 8)
            return ".xx";

        return ".xxo";
    }

    internal static string DisplayFileName(Node3D? root, string path, bool host = false)
    {
        var key = host ? HostName : SourceName;
        return root?.HasMeta(key) == true ? root.GetMeta(key).AsString() : Path.GetFileName(path);
    }

    internal static bool IsReplacement(Node3D? root, string source)
    {
        return root is not null ? root.HasMeta(ReplacementFrame) : Path.GetExtension(source).Equals(".xxo", StringComparison.OrdinalIgnoreCase);
    }

    internal static string MaterialNotice(Node3D root)
    {
        return root.HasMeta(MissingMaterials) ? root.GetMeta(MissingMaterials).AsString() : "";
    }

    private static XxModel ReadModel(string name, byte[] bytes)
    {
        var model = XxModel.DecodeNative(bytes, name);
        model.ValidateMaterialIndices();
        return model;
    }

    private static Node3D LoadNative(XxFrame frame, XxModel? model, PoserAssetSource source, PoserAssetSource? host)
    {
        var missing = new SortedSet<int>();
        var root = AccessoryAssets.CreateNative(frame, new(model) { ReadMissingTexture = ReadMissingTexture, MissingSlots = missing })
            ?? throw new InvalidDataException($"'{source.Name}' contains no visible mesh geometry.");
        if (missing.Count != 0)
            root.SetMeta(MissingMaterials, $"Unresolved material slots: {string.Join(", ", missing)}. Choose a host XX to supply their materials.");

        return root;

        byte[]? ReadMissingTexture(string name)
        {
            if (Path.IsPathRooted(name))
                return null;

            string relative = name.Replace('\\', Path.DirectorySeparatorChar);
            var bytes = source.ReadSibling(relative) ?? host?.ReadSibling(relative);
            if (bytes is null && (source.Virtual || host?.Virtual == true))
                throw new FileNotFoundException($"Cannot access native texture '{name}' beside '{host?.Name ?? source.Name}'.", name);
            return bytes;
        }
    }
}
