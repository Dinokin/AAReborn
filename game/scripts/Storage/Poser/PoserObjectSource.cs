using AAReborn.Formats;
using AAReborn.Formats.Original.Models;
using AAReborn.Poser;

namespace AAReborn.Storage.Poser;

internal static class PoserObjectSource
{
    internal static ObjectFormat? NamedFormat(PoserAssetSource source)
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

    internal static ObjectFormat DetectFormat(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(GlbFormat.Signature))
            return ObjectFormat.Glb;

        return XxModel.DetectFormat(bytes).HasValue ? ObjectFormat.Model : ObjectFormat.ReplacementFrame;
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
                if (GlbFormat.ReadDocument(bytes, CollectGlbSibling).IsEmpty)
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
                    if (!surface.IsRenderable || surface.MaterialIndex >= model.Materials.Length)
                        continue;

                    string texture = model.Materials[surface.MaterialIndex].Texture;

                    if (texture.Length != 0 && seen.Add(texture) && !model.Textures.ContainsKey(texture))
                        ReadNativeSibling(source, host, texture, addSibling);
                }

            foreach (XxFrame child in frame.Children)
                CollectTextures(child);
        }
    }

    internal static XxModel ReadModel(string name, byte[] bytes)
    {
        var model = XxModel.DecodeNative(bytes, name);
        model.ValidateMaterialIndices();

        return model;
    }

    internal static byte[]? ReadNativeSibling(PoserAssetSource source, PoserAssetSource? host, string name, Action<PoserAssetSource, string>? addSibling)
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

            long length = input.Length;

            if (length > Array.MaxLength)
                throw new IOException("The file is too large to read into memory.");

            byte[] texture = GC.AllocateUninitializedArray<byte>((int)length);
            input.ReadExactly(texture);

            return texture;
        }

        if (addSibling is not null || source.Virtual || host?.Virtual == true)
            throw new FileNotFoundException($"Cannot access native texture '{name}' beside '{host?.Name ?? source.Name}'.", name);

        return null;
    }

    internal enum ObjectFormat
    {
        Glb,
        Model,
        ReplacementFrame
    }
}