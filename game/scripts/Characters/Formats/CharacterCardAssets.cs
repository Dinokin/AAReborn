using System.Security.Cryptography;

internal static class CharacterCardAssets
{
    private const int MaximumPathCharacters = 8192;
    private const int AssetFooterBytes = 20;
    private const int AssetFooterMarkerBytes = 8;
    private const int NativeGenderOffset = 0x14;

    internal static RosterMember Install(RosterMember member, string directory)
    {
        Validate(member.Appearance, member.EmbeddedAssets);
        if (member.ImportedCardData is { Length: 0 })
        {
            InstallFiles(directory, member.EmbeddedAssets);

            return member with
            {
                EmbeddedAssets = []
            };
        }
        byte[]? imported = member.ImportedCardData;
        byte[] source = imported is { Length: > 0 } ? RosterCard.AppearanceSource(imported) : member.NativeCard!;
        int preview = RosterCard.PreviewLength(source);
        var overrides = CardModelOverrides.Read(source, preview);
        byte[] metadata = CardModelOverrides.WithoutEmbeddedAssets(source);
        CharacterEmbeddedAsset[] embedded = [.. overrides?.EmbeddedAssets() ?? [], .. member.EmbeddedAssets];
        InstallFiles(directory, embedded);
        var appearance = member.Appearance;
        if (overrides is not null && appearance?.SourceCardPath is null)
        {
            byte[] digest = SHA256.HashData(metadata);
            string hash = Convert.ToHexString(digest).ToLowerInvariant();
            string path = $"override/cards/{hash}.png";
            CharacterEmbeddedAsset[] metadataFile = [new(path, metadata)];
            InstallFiles(directory, metadataFile);
            appearance = (appearance ?? new CharacterAppearanceSettings()) with
            {
                SourceCardPath = path
            };
        }

        return member with
        {
            Appearance = appearance,
            ImportedCardData = [],
            EmbeddedAssets = []
        };
    }

    internal static ClassData InstallClass(ClassData data, string directory)
    {
        var roster = new Dictionary<int, RosterMember>();
        foreach (var entry in data.Roster)
        {
            roster.Add(entry.Key, Install(entry.Value, directory));
        }

        return data with
        {
            Roster = roster
        };
    }

    internal static CreatorDocument PrepareCard(CreatorDocument document, string directory)
    {
        Validate(document.Appearance, document.EmbeddedAssets);
        var stored = document.Clone();
        byte[] source = ReadSourceCard(document.Appearance, document.ImportedCard, directory);
        int sourcePreview = source.Length == 0 ? 0 : RosterCard.PreviewLength(source);
        var overrides = source.Length == 0 ? new CardModelOverrides() : CardModelOverrides.Read(source, sourcePreview) ?? new CardModelOverrides();
        overrides.WithEmbeddedAssets(document.EmbeddedAssets);
        var assets = overrides.EmbeddedAssets().ToDictionary(
            asset => asset.Path,
            asset => asset,
            StringComparer.OrdinalIgnoreCase);
        if (document.EmbedCharacterAssets)
        {
            foreach (string path in ReferencedPaths(document, overrides))
            {
                if (assets.ContainsKey(path))
                {
                    continue;
                }
                byte[] bytes = ReadAsset(directory, path) ?? throw new InvalidDataException($"Character asset is missing: {path}");
                assets.Add(path, new(path, bytes));
            }
        }
        else
        {
            CharacterEmbeddedAsset[] installedAssets = assets.Values.ToArray();
            InstallFiles(directory, installedAssets);
        }
        stored.ImportedCard = CompactSourceCard(document, source);
        stored.Cover = CreatorCardFile.CleanPreview(document.Cover);
        stored.EmbeddedAssets = document.EmbedCharacterAssets ? assets.Values.ToArray() : [];
        if (stored.Appearance is { } appearance)
        {
            stored.Appearance = appearance with
            {
                SourceCardPath = null
            };
        }

        return stored;
    }

    private static byte[] CompactSourceCard(CreatorDocument document, byte[] source)
    {
        byte[] original = source.Length == 0 ? document.ImportedCard : source;
        if (original.Length == 0)
        {
            return [];
        }
        byte[] metadata = CardModelOverrides.WithoutEmbeddedAssets(original);
        int previewLength = RosterCard.PreviewLength(metadata);
        byte[] originalPreview = metadata.AsSpan(0, previewLength).ToArray();
        byte[] preview = CreatorCardFile.CleanPreview(originalPreview);
        byte[] native = document.ToMember().NativeCard!;
        int nativeStart = RosterCard.PreviewLength(native);
        int nativeLength = native.Length - nativeStart;
        var card = new byte[preview.Length + nativeLength];
        preview.CopyTo(card, 0);
        // Preserve opaque AAU metadata alongside the editor's current native fields.
        var nativeFields = native.AsSpan(nativeStart);
        var targetFields = card.AsSpan(preview.Length);
        nativeFields.CopyTo(targetFields);
        // Imported rules keep their original gender applicability after editor gender changes.
        card[preview.Length + NativeGenderOffset] = metadata[previewLength + NativeGenderOffset];

        return card;
    }

    internal static byte[] ReadSourceCard(CharacterAppearanceSettings? appearance, byte[] fallback, string directory)
    {
        if (appearance?.SourceCardPath is not { } path)
        {
            return fallback.Length == 0 ? fallback : RosterCard.AppearanceSource(fallback);
        }

        return ReadAsset(directory, path) ?? throw new InvalidDataException($"Character override metadata is missing: {path}");
    }

    internal static bool HasEmbeddedAssets(byte[] card)
    {
        int footer = card.Length - AssetFooterBytes;

        return footer >= 0 && card.AsSpan(footer, AssetFooterMarkerBytes).SequenceEqual("MODCARD3"u8);
    }

    internal static byte[]? ReadAsset(string directory, string relative)
    {
        string path = AssetPath(directory, relative);

        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    internal static void Validate(CharacterAppearanceSettings? appearance, CharacterEmbeddedAsset[] assets)
    {
        if (appearance?.SourceCardPath is { } source)
        {
            CardModelOverrides.NormalizeAssetPath(source);
        }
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
            string output = "override/" + rule.OutputPath;
            CardModelOverrides.NormalizeAssetPath(output);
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
            string parent = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(parent);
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
        string current = Path.GetFullPath(directory);
        foreach (string part in normalized.Split('/'))
        {
            if (new DirectoryInfo(current).LinkTarget is not null)
            {
                throw new InvalidDataException("Character assets cannot use linked folders.");
            }
            string next = Path.Combine(current, part);
            if (!OperatingSystem.IsWindows() && Directory.Exists(current))
            {
                next = Directory.EnumerateFileSystemEntries(current).FirstOrDefault(
                    entry => Path.GetFileName(entry).Equals(part, StringComparison.OrdinalIgnoreCase)) ?? next;
            }
            current = next;
        }
        if (new FileInfo(current).LinkTarget is not null)
        {
            throw new InvalidDataException("Character assets cannot use linked files.");
        }

        return current;
    }
}
