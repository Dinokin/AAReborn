using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    private AssetFile? ReadEditedOverride(string? archive, string member)
    {
        CharacterFileOverride[] rules = Appearance?.FileOverrides ?? [];
        foreach (var rule in rules.Reverse())
        {
            string input = rule.InputPath.Replace('\\', '/');
            int separator = input.IndexOf('/');
            string sourceMember = separator < 0 ? input : input[(separator + 1)..];
            bool archiveMatches = separator < 0;
            if (separator >= 0 && archive is not null)
            {
                string sourceArchive = input[..separator];
                string sourceName = ArchiveName(sourceArchive);
                string targetName = ArchiveName(archive);
                archiveMatches = sourceName.Equals(targetName, StringComparison.OrdinalIgnoreCase);
            }
            if (!archiveMatches || !sourceMember.Equals(member, StringComparison.OrdinalIgnoreCase) || rule.OutputPath.Length == 0)
            {
                continue;
            }
            string path = "override/" + rule.OutputPath;
            byte[]? bytes = ReadLooseAsset(path);

            return bytes is null ? null : new AssetFile(rule.OutputPath, bytes);
        }

        return null;
    }

    internal byte[]? ReadLooseAsset(string dataRelative)
    {
        string path = AauCardMetadata.NormalizeAssetPath(dataRelative);
        if (_attachedAssets.TryGetValue(path, out var bytes))
        {
            return bytes;
        }
        if (Assets.Instance?.ReadDataFile(path) is { } looseBytes)
            return looseBytes;

        foreach (var blob in _metadata.Blobs.Values)
        {
            if (blob.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && blob.DecodedOffset + blob.Length <= _metadata.DecodedAssets.Length)
            {
                return _metadata.DecodedAssets.AsSpan(blob.DecodedOffset, blob.Length).ToArray();
            }
        }

        return null;
    }
}
