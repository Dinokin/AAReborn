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
}
