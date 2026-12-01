using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    private AssetFile? ReadEditedOverride(string? archive, string member)
    {
        CharacterFileOverride[] rules = Appearance?.FileOverrides ?? [];
        string? archiveName = null;
        for (int index = rules.Length - 1; index >= 0; index--)
        {
            var rule = rules[index];
            string input = rule.InputPath.Replace('\\', '/');
            int separator = input.IndexOf('/');
            string sourceMember = separator < 0 ? input : input[(separator + 1)..];
            if (!sourceMember.Equals(member, StringComparison.OrdinalIgnoreCase) || rule.OutputPath.Length == 0)
                continue;

            if (separator >= 0 && (archive is null || !ArchiveName(input[..separator]).Equals(archiveName ??= ArchiveName(archive), StringComparison.OrdinalIgnoreCase)))
                continue;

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

        if (_metadata.Blobs.TryGetValue(path, out var blob) && blob.DecodedOffset + blob.Length <= _metadata.DecodedAssets.Length)
            return _metadata.DecodedAssets.AsSpan(blob.DecodedOffset, blob.Length).ToArray();

        return null;
    }
}
