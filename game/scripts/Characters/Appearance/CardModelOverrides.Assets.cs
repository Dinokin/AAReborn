using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

internal sealed record CharacterEmbeddedAsset(string Path, byte[] Bytes);

internal sealed partial class CardModelOverrides
{
    private readonly Dictionary<string, byte[]> _attachedAssets = new(StringComparer.OrdinalIgnoreCase);

    internal IReadOnlyList<CharacterEmbeddedAsset> EmbeddedAssets(string? folder = null)
    {
        if (_metadata.HasInlineAssets)
        {
            throw new InvalidDataException("Legacy inline character assets are not supported for extraction.");
        }
        var embeddedAssets = new List<CharacterEmbeddedAsset>();
        string? prefix = folder is null ? null : folder + "/";
        if (_metadata.DecodedAssets.Length > 0)
        {
            foreach (var blob in _metadata.Blobs.Values)
            {
                if (prefix is not null && !blob.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                byte[] bytes = _metadata.DecodedAssets.AsSpan(blob.DecodedOffset, blob.Length).ToArray();
                embeddedAssets.Add(new(blob.Path, bytes));
            }
        }
        foreach (var asset in _attachedAssets)
        {
            if (prefix is not null && !asset.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            embeddedAssets.RemoveAll(
                current => current.Path.Equals(asset.Key, StringComparison.OrdinalIgnoreCase));
            embeddedAssets.Add(new(asset.Key, asset.Value));
        }

        return embeddedAssets;
    }

    internal IReadOnlyList<string> ReferencedAssetPaths()
    {
        return _assetReferences.ToArray();
    }

    internal CardModelOverrides WithEmbeddedAssets(CharacterEmbeddedAsset[]? assets)
    {
        _attachedAssets.Clear();
        if (assets is not null)
        {
            foreach (var asset in assets)
            {
                string path = AauCardMetadata.NormalizeAssetPath(asset.Path);
                _attachedAssets[path] = asset.Bytes;
                _assetReferences.Add(path);
            }
        }

        return this;
    }
}
