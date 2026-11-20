using System.Buffers.Binary;
using System.Globalization;

internal sealed record ArchiveMember(string Pack, string Member);

internal sealed partial class CardModelOverrides
{
    private const string SkinTextureArchive = "jg2e03_00_00";
    private const int PngSignatureBytes = 8;
    private const int PngChunkHeaderBytes = 8;
    private const int PngChunkOverheadBytes = 12;
    private const int TanComponentCount = 5;
    private sealed record Redirect(string Archive, string Member, string TargetArchive, string TargetMember);
    private static readonly byte[] EmptyTan = Convert.FromHexString("424D7E000000000000007A0000006C0000000100000001000000010018000000000004000000130B0000130B00000000000000000000424752730000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000200000000000000000000000000000000000000");
    private readonly List<Redirect> _redirects = [];
    private string _tan = "";
    private bool _hasTanColor;
    private uint _tanColor;

    internal CharacterAppearanceSettings? Appearance
    {
        get; private set;
    }
    internal string CustomTan => _tan;
    internal uint? CustomTanColor => _hasTanColor ? _tanColor : null;

    internal CardModelOverrides WithAppearance(CharacterAppearanceSettings? appearance)
    {
        Appearance = appearance;

        return this;
    }

    internal ArchiveMember ResolveArchive(string pack, string member)
    {
        string archive = ArchiveName(pack);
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

    private static bool IsTexture(string name)
    {
        return Path.GetExtension(name).ToLowerInvariant() is ".bmp" or ".tga" or ".png" or ".dds";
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
