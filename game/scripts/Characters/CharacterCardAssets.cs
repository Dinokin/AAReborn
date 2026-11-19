using System.Buffers.Binary;

internal static class CharacterCardAssets
{
    private const int MaximumPathCharacters = 8192;
    private const int AssetFooterBytes = 20;
    private const int AssetFooterMarkerBytes = 8;
    private const int PngEndBytes = 12;
    private const int PngChunkHeaderBytes = 8;
    private const int NativeGenderOffset = 0x14;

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
        if (HasEmbeddedAssets(sourceCardBytes))
        {
            var overrides = CardModelOverrides.Read(sourceCardBytes, preview) ?? throw new InvalidDataException("Could not read embedded AAU assets.");
            embedded = [.. overrides.EmbeddedAssets(), .. embedded];
            metadata = CardModelOverrides.WithoutEmbeddedAssets(sourceCardBytes);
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
        if (sourceCardBytes.Length > 0 && sourceCardBytes[sourcePreview + NativeGenderOffset] != document.Gender)
        {
            sourceCardBytes = [];
            sourcePreview = 0;
        }
        var aauChunk = RosterCard.AauChunk(sourceCardBytes.AsSpan(0, sourcePreview));
        if (styleSave.UpdatedChunk is not null)
            aauChunk = styleSave.UpdatedChunk;
        aauChunk = document.WriteAauSliderEdits(aauChunk);
        var blob = CardModelOverrides.CompressedAssets(sourceCardBytes, sourcePreview);
        bool unchangedBlob = document.EmbedCharacterAssets && !blob.IsEmpty && document.EmbeddedAssets.Length == 0 &&
            document.Appearance is null && document.EyeTextureFile is null && document.EyeHighlightFile is null && !document.AauAssetReferencesEdited;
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
            if (document.EmbedCharacterAssets)
            {
                int originalAssetCount = assets.Count;
                foreach (string path in ReferencedPaths(document, overrides))
                {
                    if (!assets.ContainsKey(path))
                    {
                        byte[]? asset = ReadAsset(directory, path);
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
                    var block = CardModelOverrides.BuildAssetBlock(aauChunk, assets.Values);
                    aauChunk = block.Chunk;
                    blob = block.Compressed;
                }
            }
            else
            {
                CharacterEmbeddedAsset[] looseAssets = assets.Values.ToArray();
                InstallFiles(directory, looseAssets);
                blob = [];
            }
        }
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        RosterCard.WriteAppearancePreview(
            writer,
            member,
            native.AsSpan(0, preview),
            aauChunk);
        int nativeStart = (int)stream.Length;
        writer.Write(native.AsSpan(preview));
        if (!aauChunk.IsEmpty)
        {
            int blobStart = (int)stream.Length;
            int fileLength = blobStart + blob.Length + AssetFooterBytes;
            int aauStart = nativeStart - aauChunk.Length - PngEndBytes + PngChunkHeaderBytes;
            writer.Write(blob);
            writer.Write("MODCARD3"u8);
            writer.Write(fileLength - blobStart);
            writer.Write(fileLength - aauStart);
            writer.Write(fileLength - nativeStart);
        }

        return stream.ToArray();
    }

    internal static bool HasEmbeddedAssets(byte[] card)
    {
        int footer = card.Length - AssetFooterBytes;

        if (footer < 0 || !card.AsSpan(footer, AssetFooterMarkerBytes).SequenceEqual("MODCARD3"u8))
        {
            return false;
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(card.AsSpan(footer + AssetFooterMarkerBytes)) > AssetFooterBytes;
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
            CardModelOverrides.NormalizeAssetPath(outputAssetPath);
        }
        foreach (var asset in assets)
        {
            if (asset is null || asset.Bytes is null || string.IsNullOrEmpty(asset.Path))
            {
                throw new InvalidDataException("Invalid embedded character asset.");
            }
            CardModelOverrides.NormalizeAssetPath(asset.Path);
        }
    }

    private static IEnumerable<string> ReferencedPaths(CreatorDocument document, CardModelOverrides overrides)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in overrides.ReferencedAssetPaths())
        {
            string effective = EffectiveTexturePath(path, document.Appearance);
            paths.Add(effective);
        }
        foreach (var rule in document.Appearance?.FileOverrides ?? [])
        {
            paths.Add("override/" + rule.OutputPath.Replace('\\', '/'));
        }
        if (document.Appearance?.SkinTable is { Length: > 0 } skin && skin.IndexOfAny(['/', '\\']) >= 0)
        {
            paths.Add("override/" + skin.Replace('\\', '/'));
        }
        if (document.Appearance?.BodyStyle is { Length: > 0 } body)
        {
            string relative = $"override/meshes/body/{body}";
            foreach (string name in Assets.Instance.DataFileNames(relative))
            {
                paths.Add(relative + "/" + name);
            }
        }
        if (document.Appearance?.Tan is { Length: > 0 } tan)
        {
            string relative = $"override/tan/{tan}";
            foreach (string name in Assets.Instance.DataFileNames(relative))
            {
                paths.Add(relative + "/" + name);
            }
        }
        var member = document.ToMember();
        int preview = RosterCard.PreviewLength(member.NativeCard!);
        var native = member.NativeCard!.AsSpan(preview).ToArray();
        foreach (string path in CharacterExternalTextures.ReferencedPaths(native))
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
        string normalized = CardModelOverrides.NormalizeAssetPath(relative);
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
