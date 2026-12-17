using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    internal byte[]? ReadLooseAsset(string dataRelative, bool optional = false)
    {
        string path = AauCardMetadata.NormalizeAssetPath(dataRelative);

        if (_attachedAssets.TryGetValue(path, out byte[]? bytes))
            return bytes;

        Assets? assets = Assets.Instance;

        if (assets?.ReadDataFile(path, true) is { } looseBytes)
            return looseBytes;

        byte[]? embedded = ReadPackedAsset(path);

        if (embedded is null && !optional)
            assets?.ReportMissingAsset(path);

        return embedded;
    }

    internal byte[]? ReadEmbeddedAsset(string path) => _attachedAssets.TryGetValue(path, out byte[]? bytes) ? bytes : ReadPackedAsset(path);

    private byte[]? ReadPackedAsset(string path)
    {
        if (_metadata.Blobs.TryGetValue(path, out AauCardMetadata.Blob blob) && blob.DecodedOffset + blob.Length <= _metadata.DecodedAssets.Length)
            return _metadata.DecodedAssets.AsSpan(blob.DecodedOffset, blob.Length).ToArray();

        return null;
    }
}