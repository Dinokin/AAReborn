using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Class;

namespace AAReborn.Characters;

internal static class CharacterCardAssets
{
    private const int MaximumPathCharacters = 8192;

    internal static RosterMember Install(RosterMember member, string directory)
    {
        Validate(member.Appearance, member.EmbeddedAssets);
        byte[] native = member.NativeCard!;
        int nativePreview = RosterCard.PreviewLength(native);
        var nativeChunk = RosterCard.AauChunk(native.AsSpan(0, nativePreview));
        byte[] sourceCardBytes = member.ImportedCardData ?? native;
        int preview = RosterCard.PreviewLength(sourceCardBytes);
        CharacterEmbeddedAsset[] embedded = member.EmbeddedAssets;
        byte[] metadata = sourceCardBytes;
        if (RosterCard.HasEmbeddedAssets(sourceCardBytes))
        {
            var overrides = CardModelOverrides.Read(sourceCardBytes, preview) ?? throw new InvalidDataException("Could not read embedded AAU assets.");
            embedded = [.. overrides.EmbeddedAssets(), .. embedded];
            metadata = AauCardMetadata.WithoutEmbeddedAssets(sourceCardBytes);
        }
        InstallFiles(directory, embedded);
        var metadataChunk = RosterCard.AauChunk(metadata.AsSpan(0, preview));
        return member with
        {
            ImportedCardData = nativeChunk.IsEmpty && !metadataChunk.IsEmpty ? metadata : null,
            EmbeddedAssets = []
        };
    }

    internal static ClassData InstallClass(ClassData classDetails, string directory)
    {
        var roster = new Dictionary<int, RosterMember>();
        foreach (var entry in classDetails.Roster)
        {
            roster.Add(entry.Key, Install(entry.Value, directory));
        }

        return classDetails with
        {
            Roster = roster
        };
    }

    internal static byte[] BuildCard(CreatorDocument document, string directory)
    {
        Validate(document.Appearance, document.EmbeddedAssets);
        if (document.AauAssetReferencesEdited)
        {
            foreach (var rule in document.AauFileRules(allStyles: true))
            {
                if (string.IsNullOrWhiteSpace(rule.InputPath) || string.IsNullOrWhiteSpace(rule.OutputPath))
                    throw new InvalidDataException("Each AA2U file override needs an input and replacement.");
            }
        }
        var styleSave = document.WriteAauStyleData(document.ToMember());
        var member = styleSave.Member;
        byte[] native = member.NativeCard!;
        int preview = RosterCard.PreviewLength(native);
        byte[] sourceCardBytes = document.ImportedCard;
        int sourcePreview = sourceCardBytes.Length == 0 ? 0 : RosterCard.PreviewLength(sourceCardBytes);
        if (sourceCardBytes.Length > 0 && RosterCard.CardGender(sourceCardBytes) != document.Gender)
        {
            sourceCardBytes = [];
            sourcePreview = 0;
        }
        var aauChunk = RosterCard.AauChunk(sourceCardBytes.AsSpan(0, sourcePreview));
        if (styleSave.UpdatedChunk is not null)
            aauChunk = styleSave.UpdatedChunk;
        aauChunk = document.WriteAauSliderEdits(aauChunk);
        aauChunk = document.WriteAauEyeEdits(aauChunk);
        var blob = RosterCard.CompressedAssets(sourceCardBytes, sourcePreview);
        bool unchangedBlob = document.EmbedCharacterAssets && !blob.IsEmpty && document.EmbeddedAssets.Length == 0 &&
            document.Appearance is null && !document.HasAauEyeEdits && !document.AauAssetReferencesEdited;
        if (!unchangedBlob)
        {
            var overrides = CardModelOverrides.Read(sourceCardBytes, sourcePreview);
            if (overrides is null && !blob.IsEmpty)
            {
                throw new InvalidDataException("Could not read embedded AAU assets.");
            }
            overrides ??= new CardModelOverrides();
            var originalReferences = overrides.ReferencedAssetPaths();
            overrides.WithEmbeddedAssets(document.EmbeddedAssets);
            var assets = overrides.EmbeddedAssets().ToDictionary(
                asset => asset.Path,
                StringComparer.OrdinalIgnoreCase);
            var references = document.HasAauEyeEdits ? AauCardMetadata.ReadReferencedAssetPaths(aauChunk) : originalReferences;
            if (document.EmbedCharacterAssets)
            {
                int originalAssetCount = assets.Count;
                foreach (string path in ReferencedPaths(document, references))
                {
                    if (!assets.ContainsKey(path))
                    {
                        byte[]? asset = ReadAsset(directory, path) ?? CharacterExternalTextures.ReadPackedIris(path);
                        if (asset is not null)
                        {
                            assets.Add(path, new(path, asset));
                        }
                        else if (blob.IsEmpty || !originalReferences.Contains(path, StringComparer.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException($"Character asset is missing: {path}");
                        }
                    }
                }
                if (blob.IsEmpty || assets.Count != originalAssetCount || document.EmbeddedAssets.Length > 0)
                {
                    var block = AauCardMetadata.BuildAssetBlock(aauChunk, assets.Values);
                    aauChunk = block.Chunk;
                    blob = block.Compressed;
                }
            }
            else
            {
                foreach (string path in references)
                {
                    if (!assets.ContainsKey(path) && CharacterExternalTextures.ReadPackedIris(path) is { } texture)
                        assets.Add(path, new(path, texture));
                }
                CharacterEmbeddedAsset[] looseAssets = assets.Values.ToArray();
                InstallFiles(directory, looseAssets);
                blob = [];
            }
        }
        return RosterCard.WriteStandalone(member, native.AsSpan(0, preview), aauChunk, blob);
    }

    internal static byte[]? ReadAsset(string directory, string relative)
    {
        string path = AssetPath(directory, relative);

        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    internal static void Validate(CharacterAppearanceSettings? appearance, CharacterEmbeddedAsset[] assets)
    {
        foreach (var rule in appearance?.FileOverrides ?? [])
        {
            if (rule is null || string.IsNullOrWhiteSpace(rule.InputPath) || string.IsNullOrWhiteSpace(rule.OutputPath) || rule.InputPath.Length > MaximumPathCharacters || rule.OutputPath.Length > MaximumPathCharacters)
            {
                throw new InvalidDataException("Each file override needs an input path and an output path.");
            }
            string input = rule.InputPath.Replace('\\', '/');
            string[] parts = input.Split('/');
            if (parts.Length > 2 || parts.Any(
                part => part.Length == 0 || part is "." or ".." || part.Any(char.IsControl) || part.IndexOfAny(['\0', ':', '*', '?', '"', '<', '>', '|']) >= 0))
            {
                throw new InvalidDataException("Override input must be an archive/member path or a texture name.");
            }
            string outputAssetPath = "override/" + rule.OutputPath;
            AauCardMetadata.NormalizeAssetPath(outputAssetPath);
        }
        foreach (var asset in assets)
        {
            if (asset is null || asset.Bytes is null || string.IsNullOrEmpty(asset.Path))
            {
                throw new InvalidDataException("Invalid embedded character asset.");
            }
            AauCardMetadata.NormalizeAssetPath(asset.Path);
        }
    }

    private static IEnumerable<string> ReferencedPaths(CreatorDocument document, IReadOnlyList<string> references)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in references)
        {
            string effective = EffectiveTexturePath(path, document.Appearance);
            paths.Add(effective);
        }
        foreach (var rule in document.Appearance?.FileOverrides ?? [])
        {
            paths.Add("override/" + rule.OutputPath.Replace('\\', '/'));
        }
        var member = document.ToMember();
        var selections = RosterCard.ReadEyeTexturePaths(RosterCard.NativeFields(member.NativeCard!));
        foreach (string path in CharacterExternalTextures.ReferencedPaths(selections))
        {
            string effective = EffectiveTexturePath(path, document.Appearance);
            paths.Add(effective);
        }

        return paths;
    }

    private static string EffectiveTexturePath(string path, CharacterAppearanceSettings? appearance)
    {
        if (!path.StartsWith("texture/", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }
        string name = Path.GetFileName(path);
        CharacterFileOverride[] rules = appearance?.FileOverrides ?? [];
        foreach (var rule in rules.Reverse())
        {
            if (rule.InputPath.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return "override/" + rule.OutputPath.Replace('\\', '/');
            }
        }

        return path;
    }

    private static void InstallFiles(string directory, CharacterEmbeddedAsset[] assets)
    {
        foreach (var asset in assets)
        {
            AssetPath(directory, asset.Path);
        }
        foreach (var asset in assets)
        {
            string path = AssetPath(directory, asset.Path);
            if (File.Exists(path))
            {
                continue;
            }
            string parentDirectory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(parentDirectory);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, asset.Bytes);
                File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }
    }

    private static string AssetPath(string directory, string relative)
    {
        string normalized = AauCardMetadata.NormalizeAssetPath(relative);
        string resolvedPath = Path.GetFullPath(directory);
        foreach (string part in normalized.Split('/'))
        {
            if (new DirectoryInfo(resolvedPath).LinkTarget is not null)
            {
                throw new InvalidDataException("Character assets cannot use linked folders.");
            }
            string nextPath = Path.Combine(resolvedPath, part);
            if (!OperatingSystem.IsWindows() && Directory.Exists(resolvedPath))
            {
                nextPath = Directory.EnumerateFileSystemEntries(resolvedPath).FirstOrDefault(
                    entry => Path.GetFileName(entry).Equals(part, StringComparison.OrdinalIgnoreCase)) ?? nextPath;
            }
            resolvedPath = nextPath;
        }
        if (new FileInfo(resolvedPath).LinkTarget is not null)
        {
            throw new InvalidDataException("Character assets cannot use linked files.");
        }

        return resolvedPath;
    }
}
