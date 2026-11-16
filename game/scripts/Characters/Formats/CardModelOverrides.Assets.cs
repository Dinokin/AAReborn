using System.Buffers.Binary;

internal sealed record CharacterEmbeddedAsset(string Path, byte[] Bytes);

internal sealed partial class CardModelOverrides
{
    private const int FooterNativeOffset = 16;
    private sealed record AssetFooter(int BlobStart);
    private readonly HashSet<string> _assetReferences = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _attachedAssets = new(StringComparer.OrdinalIgnoreCase);
    private int _assetVersion;
    private bool _hasInlineAssets;

    internal static byte[] WithoutEmbeddedAssets(byte[] card)
    {
        int preview = RosterCard.PreviewLength(card);
        var footer = ReadAssetFooter(card, preview);
        int tagStart = FindTags(card, preview);
        if (tagStart < MinimumTagStart)
        {
            return card;
        }
        var overrides = Read(card, preview);
        if (overrides is null || overrides._assetVersion != SupportedVersion || overrides._hasInlineAssets)
        {
            throw new InvalidDataException("Character card embedded assets could not be externalized.");
        }
        if (footer is null)
        {
            return card;
        }

        // AAU retains its raw metadata and native card bytes, truncating at the bulk-data offset.
        return card.AsSpan(0, footer.BlobStart).ToArray();
    }

    internal IReadOnlyList<CharacterEmbeddedAsset> EmbeddedAssets()
    {
        if (_hasInlineAssets)
        {
            throw new InvalidDataException("Legacy inline character assets are not supported for extraction.");
        }
        var result = new List<CharacterEmbeddedAsset>();
        if (_decoded.Length > 0)
        {
            foreach (var blob in _blobs.Values)
            {
                byte[] bytes = _decoded.AsSpan(blob.Offset, blob.Length).ToArray();
                result.Add(new(blob.Path, bytes));
            }
        }
        foreach (var asset in _attachedAssets)
        {
            result.RemoveAll(
                current => current.Path.Equals(asset.Key, StringComparison.OrdinalIgnoreCase));
            result.Add(new(asset.Key, asset.Value));
        }

        return result;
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
                string path = NormalizeAssetPath(asset.Path);
                _attachedAssets[path] = asset.Bytes;
                _assetReferences.Add(path);
            }
        }

        return this;
    }

    internal byte[]? ReadLooseAsset(string dataRelative)
    {
        string path = NormalizeAssetPath(dataRelative);
        if (_attachedAssets.TryGetValue(path, out var bytes))
        {
            return bytes;
        }
        foreach (var blob in _blobs.Values)
        {
            if (blob.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && blob.Offset + blob.Length <= _decoded.Length)
            {
                return _decoded.AsSpan(blob.Offset, blob.Length).ToArray();
            }
        }

        return Assets.Instance?.ReadDataFile(path);
    }

    internal static string NormalizeAssetPath(string path)
    {
        string normalized = path.Replace('\\', '/');
        string[] parts = normalized.Split('/');
        if (parts.Any(
            part => part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.Any(char.IsControl) || part.IndexOfAny(['\0', ':', '*', '?', '"', '<', '>', '|']) >= 0))
        {
            throw new InvalidDataException("Invalid character asset path.");
        }
        bool allowed = parts[0].Equals("override", StringComparison.OrdinalIgnoreCase) && parts.Length >= 2 ||
            parts.Length == 3 && parts[0].Equals("texture", StringComparison.OrdinalIgnoreCase) &&
            (parts[1].Equals("eye", StringComparison.OrdinalIgnoreCase) || parts[1].Equals("hilight", StringComparison.OrdinalIgnoreCase));
        if (!allowed)
        {
            throw new InvalidDataException("Character assets must be inside the original override or eye texture folders.");
        }

        return normalized;
    }

    private static AssetFooter? ReadAssetFooter(byte[] card, int preview)
    {
        int footer = card.Length - FooterBytes;
        if (footer < 0 || !card.AsSpan(footer, FooterMarkerBytes).SequenceEqual("MODCARD3"u8))
        {
            return null;
        }
        long blobStart = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card.AsSpan(footer + FooterBlobOffset));
        long tagStart = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card.AsSpan(footer + FooterTagOffset));
        long nativeStart = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card.AsSpan(footer + FooterNativeOffset));
        if (nativeStart != preview || blobStart < preview + sizeof(uint) || blobStart > footer ||
            tagStart < MinimumTagStart || tagStart > preview - PngChunkOverheadBytes ||
            !card.AsSpan((int)tagStart - TagBytes, TagBytes).SequenceEqual("aaUd"u8))
        {
            throw new InvalidDataException("Invalid character asset footer.");
        }

        return new((int)blobStart);
    }

    private static string AssetPath(BlobKind kind, string name)
    {
        string root = kind switch
        {
            BlobKind.Eye => "texture/eye/",
            BlobKind.Highlight => "texture/hilight/",
            BlobKind.Override => "override/",
            _ => throw new InvalidDataException("Unknown character asset kind.")
        };
        string path = root + name;

        return NormalizeAssetPath(path);
    }

    private void ReferenceAsset(BlobKind kind, string name)
    {
        if (name.Length > 0)
        {
            string path = AssetPath(kind, name);
            _assetReferences.Add(path);
        }
    }

    private void ReferenceTan(string tan)
    {
        if (tan.Length == 0)
        {
            return;
        }
        for (int component = 0; component < TanComponentCount; component++)
        {
            string name = $"tan/{tan}/{component:D2}.bmp";
            ReferenceAsset(BlobKind.Override, name);
        }
    }
}
