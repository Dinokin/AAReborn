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
            foreach (string path in _textures.Values)
            {
                string normalized = path.Replace('\\', '/');
                if (!normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                int end = normalized.LastIndexOf('/');
                string style = normalized[prefix.Length..end];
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
        return GetTable(gender, false);
    }

    internal string GetCampusSkinTable(int gender)
    {
        return GetTable(gender, true);
    }

    private string GetTable(int gender, bool campus)
    {
        string? edited = campus ? Appearance?.CampusSkinTable : Appearance?.SkinTable;
        if (edited is not null)
        {
            return edited;
        }

        string name = campus ? $"jg2pl_00_0{gender}_00_03.lst" : $"jg2p_00_0{gender}_00_02.lst";
        string pack = campus ? "jg2p00_00_00" : SkinTableArchive;
        var resolved = ResolveArchive(pack, name);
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
            if (!redirect.Member.Equals(member, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (redirect.Archive.Length == 0)
            {
                wildcard ??= redirect;
            }
            else if (ArchiveName(redirect.Archive).Equals(archive, StringComparison.OrdinalIgnoreCase))
            {
                return new ArchiveMember(ArchiveName(redirect.TargetArchive), redirect.TargetMember);
            }
        }

        return wildcard is null ? new ArchiveMember(archive, member) : new ArchiveMember(ArchiveName(wildcard.TargetArchive), wildcard.TargetMember);
    }

    internal AssetFile? ReadArchive(string pack, string member)
    {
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
            return overridden;
        }
        byte[]? global = IsTexture(resolved.Member) ? Assets.Instance.ReadGlobalTexture(resolved.Member) : null;
        byte[]? bytes = global ?? Assets.Instance.ReadMember(resolved.Pack, resolved.Member);

        return bytes is null ? null : new AssetFile(resolved.Member, bytes);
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
            if (!rule.Member.Equals(member, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (rule.Archive.Length == 0)
            {
                wildcard ??= rule;
            }
            else if (ArchiveName(rule.Archive).Equals(ArchiveName(pack), StringComparison.OrdinalIgnoreCase))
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
            bool archiveMatches = rule.Archive.Length > 0 && ArchiveName(rule.Archive).Equals(ArchiveName(pack), StringComparison.OrdinalIgnoreCase);
            if (!rule.Member.Equals(member, StringComparison.OrdinalIgnoreCase) || (exact ? !archiveMatches : rule.Archive.Length > 0))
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
        string key = BodyTextureKey(name);
        foreach (string candidate in Assets.Instance.DataFileNames(relative).OrderByDescending(
            candidate => candidate.Contains("-2K", StringComparison.OrdinalIgnoreCase)))
        {
            if (!BodyTextureKey(candidate).Equals(key, StringComparison.OrdinalIgnoreCase))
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
        if (pack.Equals("jg2p00_00_00", StringComparison.OrdinalIgnoreCase) &&
            (member.Equals("jg2pl_00_00_00_03.lst", StringComparison.OrdinalIgnoreCase) || member.Equals("jg2pl_00_01_00_03.lst", StringComparison.OrdinalIgnoreCase)))
        {
            return Appearance?.CampusSkinTable;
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
            int field = footer + FooterTagOffset;
            long start = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card.AsSpan(field));
            if (start >= MinimumTagStart && start <= previewLength - TagBytes && card.AsSpan((int)start - TagBytes, TagBytes).SequenceEqual("aaUd"u8))
            {
                return (int)start;
            }
        }

        int offset = PngSignatureBytes;
        while (offset <= previewLength - PngChunkOverheadBytes)
        {
            uint size = BinaryPrimitives.ReadUInt32BigEndian(card.AsSpan(offset));
            if (size > previewLength - offset - PngChunkOverheadBytes)
            {
                return -1;
            }
            int type = offset + TagBytes;
            if (card.AsSpan(type, TagBytes).SequenceEqual("aaUd"u8))
            {
                return offset + PngChunkHeaderBytes;
            }
            offset += (int)size + PngChunkOverheadBytes;
        }

        return -1;
    }
}
