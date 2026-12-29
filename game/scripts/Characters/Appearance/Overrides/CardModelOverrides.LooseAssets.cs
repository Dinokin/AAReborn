using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U.Cards;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed partial class CardModelOverrides
{
    private Dictionary<string, WeakReference<byte[]>>? _packedSlices;

    internal byte[]? ReadLooseAsset(string dataRelative, bool optional = false)
    {
        string path = AauCardMetadata.NormalizeAssetPath(dataRelative);

        if (_attachedAssets.TryGetValue(path, out byte[]? bytes))
            return bytes;

        Assets? assets = Assets.Instance;

        if (assets?.ReadSharedDataFile(path) is { } looseBytes)
            return looseBytes;

        byte[]? embedded = ReadPackedAsset(path);

        if (embedded is null && !optional)
            assets?.ReportMissingAsset(path);

        return embedded;
    }

    private byte[]? ReadPackedAsset(string path)
    {
        if (!_metadata.Blobs.TryGetValue(path, out AauCardMetadata.Blob blob))
            return null;

        byte[] decoded = _metadata.DecodedAssets;

        if (blob.DecodedOffset + blob.Length > decoded.Length)
            return null;

        // Only share an embedded slice while a reader still owns it. Loose replacements are checked first on every read.
        lock (_attachedAssets)
        {
            _packedSlices ??= new Dictionary<string, WeakReference<byte[]>>(StringComparer.Ordinal);

            if (_packedSlices.TryGetValue(blob.Path, out WeakReference<byte[]>? slice) && slice.TryGetTarget(out byte[]? cached))
                return cached;

            byte[] bytes = decoded.AsSpan(blob.DecodedOffset, blob.Length).ToArray();

            if (slice is null)
                _packedSlices.Add(blob.Path, new WeakReference<byte[]>(bytes));
            else
                slice.SetTarget(bytes);

            return bytes;
        }
    }

    private byte[]? ReadOverride(string name, bool optional = false) => ReadLooseAsset($"override/{name}", optional);
}