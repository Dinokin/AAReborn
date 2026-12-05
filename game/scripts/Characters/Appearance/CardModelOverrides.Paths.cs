using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    internal byte[]? ReadLooseAsset(string dataRelative)
    {
        string path = AauCardMetadata.NormalizeAssetPath(dataRelative);
        if (_attachedAssets.TryGetValue(path, out var bytes))
        {
            return bytes;
        }
        if (Assets.Instance?.ReadDataFile(path) is { } looseBytes)
            return looseBytes;

        return ReadPackedAsset(path);
    }

    internal byte[]? ReadEmbeddedAsset(string path)
    {
        return _attachedAssets.TryGetValue(path, out var bytes) ? bytes : ReadPackedAsset(path);
    }

    private byte[]? ReadPackedAsset(string path)
    {
        if (_metadata.Blobs.TryGetValue(path, out var blob) && blob.DecodedOffset + blob.Length <= _metadata.DecodedAssets.Length)
            return _metadata.DecodedAssets.AsSpan(blob.DecodedOffset, blob.Length).ToArray();

        return null;
    }
}
