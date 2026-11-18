using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;

internal sealed record ArchiveMember(string Pack, string Member);

internal sealed partial class CardModelOverrides
{
    private const string SkinTableArchive = "jg2e00_00_00";
    private const string SkinTextureArchive = "jg2e03_00_00";
    private const int PngSignatureBytes = 8;
    private const int PngChunkHeaderBytes = 8;
    private const int PngChunkOverheadBytes = 12;
    private const int TanComponentCount = 5;
    private sealed record Redirect(string Archive, string Member, string TargetArchive, string TargetMember);
    private static readonly Regex BodyTextureName = new("^[as]00(?:-(?:1k|2k|hp|v))?_(?:00_00_|10_00_)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly byte[] EmptyTan = Convert.FromHexString("424D7E000000000000007A0000006C0000000100000001000000010018000000000004000000130B0000130B00000000000000000000424752730000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000200000000000000000000000000000000000000");
    private readonly List<Redirect> _redirects = [];
    private string _tan = "";
    private bool _hasTanColor;
    private uint _tanColor;

    internal CharacterAppearanceSettings? Appearance
    {
        get; private set;
    }
    internal string CustomTan => Appearance?.Tan ?? _tan;
    internal uint? CustomTanColor => Appearance?.TanColor ?? (_hasTanColor ? _tanColor : null);

    internal string BodyStyle
    {
        get
        {
            if (Appearance?.BodyStyle is { } edited)
            {
                return edited;
            }

            const string prefix = "meshes/body/";
            string? selected = null;
            var paths = _textures.Values.SelectMany(
                targets => targets);
            foreach (string path in paths)
            {
                string normalized = path.Replace('\\', '/');
                if (!normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                int lastSeparatorIndex = normalized.LastIndexOf('/');
                string style = normalized[prefix.Length..lastSeparatorIndex];
                if (selected is not null && selected != style)
                {
                    return "";
                }
                selected = style;
            }

            return selected ?? "";
        }
    }

    internal CardModelOverrides WithAppearance(CharacterAppearanceSettings? appearance, int gender)
    {
        Appearance = appearance;

        return this;
    }

    internal string GetSkinTable(int gender)
    {
        string? edited = Appearance?.SkinTable;
        if (edited is not null)
        {
            return edited;
        }

        string name = $"jg2p_00_0{gender}_00_02.lst";
        var resolved = ResolveArchive(SkinTableArchive, name);
        var rule = SelectArchiveRule(resolved.Pack, resolved.Member);
        if (rule is { } selected)
        {
            return selected.Replacement.Replace('\\', '/');
        }

        return resolved.Member.Equals(name, StringComparison.OrdinalIgnoreCase) ? "" : resolved.Member;
    }

    internal ArchiveMember ResolveArchive(string pack, string member)
    {
        string archive = ArchiveName(pack);
        if (SelectedTable(archive, member) is { } table)
        {
            string selected = table.Length == 0 || table.IndexOfAny(['/', '\\']) >= 0 ? member : table;

            return new ArchiveMember(archive, selected);
        }

        Redirect? wildcard = null;
        foreach (var redirect in _redirects)
        {
            if (redirect.Member != member)
            {
                continue;
            }
            if (redirect.Archive.Length == 0)
            {
                wildcard ??= redirect;
            }
            else if (ArchiveName(redirect.Archive) == archive)
            {
                return new ArchiveMember(ArchiveName(redirect.TargetArchive), redirect.TargetMember);
            }
        }

        return wildcard is null ? new ArchiveMember(archive, member) : new ArchiveMember(ArchiveName(wildcard.TargetArchive), wildcard.TargetMember);
    }

    internal AssetFile? ReadArchive(string pack, string member)
    {
        var edited = ReadEditedOverride(pack, member);
        if (edited is not null)
        {
            return edited with
            {
                IsReplacement = true
            };
        }
        var resolved = ResolveArchive(pack, member);
        if (SelectedTable(ArchiveName(pack), member) is { } table)
        {
            if (table.IndexOfAny(['/', '\\']) >= 0)
            {
                byte[]? replacement = ReadOverride(table);

                return replacement is null ? null : new AssetFile(table, replacement);
            }
            byte[]? selected = Assets.Instance.ReadMember(resolved.Pack, resolved.Member);

            return selected is null ? null : new AssetFile(resolved.Member, selected);
        }

        if (resolved.Pack.Equals(SkinTextureArchive, StringComparison.OrdinalIgnoreCase) && CustomTan.Length > 0 && TryTanComponent(resolved.Member) is { } component)
        {
            return ReadTan(component);
        }
        var overridden = FindFile(resolved.Pack, resolved.Member);
        if (overridden is not null)
        {
            return overridden with
            {
                IsReplacement = true
            };
        }
        byte[]? global = IsTexture(resolved.Member) ? Assets.Instance.ReadGlobalTexture(resolved.Member) : null;
        byte[]? bytes = global ?? Assets.Instance.ReadMember(resolved.Pack, resolved.Member);
        bool redirected = !resolved.Pack.Equals(ArchiveName(pack), StringComparison.OrdinalIgnoreCase) ||
            !resolved.Member.Equals(member, StringComparison.OrdinalIgnoreCase);

        return bytes is null ? null : new AssetFile(resolved.Member, bytes) { IsReplacement = redirected };
    }

    internal AssetFile? ReadTan(int component)
    {
        if (CustomTan.Length == 0)
        {
            return null;
        }
        string filename = component.ToString("D2", CultureInfo.InvariantCulture) + ".bmp";
        string path = $"tan/{CustomTan}/{filename}";
        byte[] bytes = ReadOverride(path) ?? EmptyTan;

        return new AssetFile(path, bytes);
    }

    private Rule? SelectArchiveRule(string pack, string member)
    {
        Rule? wildcard = null;
        foreach (var rule in _rules)
        {
            if (rule.Member != member)
            {
                continue;
            }
            if (rule.Archive.Length == 0)
            {
                wildcard ??= rule;
            }
            else if (ArchiveName(rule.Archive) == ArchiveName(pack))
            {
                return rule;
            }
        }

        return wildcard;
    }

    private AssetFile? ReadArchiveRule(string pack, string member, bool exact)
    {
        foreach (var rule in _rules)
        {
            bool archiveMatches = rule.Archive.Length > 0 && ArchiveName(rule.Archive) == ArchiveName(pack);
            if (rule.Member != member || (exact ? !archiveMatches : rule.Archive.Length > 0))
            {
                continue;
            }
            if (ReadOverride(rule.Replacement) is { } bytes)
            {
                return new AssetFile(rule.Replacement, bytes);
            }
        }

        return null;
    }

    private static int? TryTanComponent(string member)
    {
        string[] parts = Path.GetFileNameWithoutExtension(member).Split('_');
        if (parts.Length != 5 || !parts[0].Equals("A00", StringComparison.OrdinalIgnoreCase) || parts[1] != "00" || parts[2] != "00")
        {
            return null;
        }
        string extension = Path.GetExtension(member);
        if (extension != ".bmp")
        {
            return null;
        }

        return int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out int component) && component >= 0 && component < TanComponentCount ? component : null;
    }

    private static bool IsBodyTexture(string name)
    {
        return BodyTextureName.IsMatch(Path.GetFileName(name.Replace('\\', '/')));
    }

    private AssetFile? ReadBodyStyle(string style, string name)
    {
        string directory = $"meshes/body/{style}";
        string path = $"{directory}/{name}";
        byte[]? bytes = ReadOverride(path);
        if (bytes is not null)
        {
            return new AssetFile(path, bytes);
        }

        string relative = "override/" + directory;
        string textureMatchKey = BodyTextureKey(name);
        string prefix = relative + "/";
        var embedded = _attachedAssets.Keys.Concat(_blobs.Values.Select(
            blob => blob.Path)).Where(
            path => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(
            path => Path.GetFileName(path));
        var names = Assets.Instance.DataFileNames(relative).Concat(embedded).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in names.OrderByDescending(
            candidate => candidate.Contains("-2K", StringComparison.OrdinalIgnoreCase)))
        {
            if (!BodyTextureKey(candidate).Equals(textureMatchKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            string replacement = $"{directory}/{candidate}";
            bytes = ReadOverride(replacement);
            if (bytes is not null)
            {
                return new AssetFile(replacement, bytes);
            }
        }

        return null;
    }

    private static string BodyTextureKey(string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name);
        var options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        string normalized = Regex.Replace(
            stem,
            "^([as]00)-(?:1k|2k|hp|v)",
            "$1",
            options);

        return Regex.Replace(
            normalized,
            "_2x2$",
            "",
            options);
    }

    private static bool IsTexture(string name)
    {
        return Path.GetExtension(name).ToLowerInvariant() is ".bmp" or ".tga" or ".png" or ".dds";
    }

    private string? SelectedTable(string pack, string member)
    {
        if (pack.Equals(SkinTableArchive, StringComparison.OrdinalIgnoreCase) &&
            (member.Equals("jg2p_00_00_00_02.lst", StringComparison.OrdinalIgnoreCase) || member.Equals("jg2p_00_01_00_02.lst", StringComparison.OrdinalIgnoreCase)))
        {
            return Appearance?.SkinTable;
        }

        return null;
    }

    private static string ArchiveName(string archive)
    {
        return Path.GetFileNameWithoutExtension(archive.Replace('\\', '/'));
    }

    private static int FindTags(byte[] card, int previewLength)
    {
        int footer = card.Length - FooterBytes;
        if (footer >= 0 && card.AsSpan(footer, FooterMarkerBytes).SequenceEqual("MODCARD3"u8))
        {
            int tagOffsetField = footer + FooterTagOffset;
            long tagStartOffset = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card.AsSpan(tagOffsetField));
            if (tagStartOffset >= MinimumTagStart && tagStartOffset <= previewLength - TagBytes && card.AsSpan((int)tagStartOffset - TagBytes, TagBytes).SequenceEqual("aaUd"u8))
            {
                return (int)tagStartOffset;
            }
        }

        int chunkOffset = PngSignatureBytes;
        while (chunkOffset <= previewLength - PngChunkOverheadBytes)
        {
            uint chunkPayloadBytes = BinaryPrimitives.ReadUInt32BigEndian(card.AsSpan(chunkOffset));
            if (chunkPayloadBytes > previewLength - chunkOffset - PngChunkOverheadBytes)
            {
                return -1;
            }
            int chunkTypeOffset = chunkOffset + TagBytes;
            if (card.AsSpan(chunkTypeOffset, TagBytes).SequenceEqual("aaUd"u8))
            {
                return chunkOffset + PngChunkHeaderBytes;
            }
            chunkOffset += (int)chunkPayloadBytes + PngChunkOverheadBytes;
        }

        return -1;
    }
}
