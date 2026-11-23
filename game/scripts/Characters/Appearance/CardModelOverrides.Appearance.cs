using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

internal sealed record ArchiveMember(string Pack, string Member);

internal sealed partial class CardModelOverrides
{
    private const string SkinTextureArchive = "jg2e03_00_00";
    private static readonly byte[] EmptyTan = Convert.FromHexString("424D7E000000000000007A0000006C0000000100000001000000010018000000000004000000130B0000130B00000000000000000000424752730000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000200000000000000000000000000000000000000");

    internal CharacterAppearanceSettings? Appearance
    {
        get; private set;
    }
    internal string CustomTan => _metadata.Tan;
    internal uint? CustomTanColor => _metadata.HasTanColor ? _metadata.TanColor : null;

    internal CardModelOverrides WithAppearance(CharacterAppearanceSettings? appearance)
    {
        Appearance = appearance;

        return this;
    }

    internal ArchiveMember ResolveArchive(string pack, string member)
    {
        string archive = ArchiveName(pack);
        AauCardMetadata.Redirect? wildcard = null;
        foreach (var redirect in _metadata.Redirects)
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
        // AAU forwards empty redirect targets to the archive reader, making the original member unavailable.
        if (resolved.Pack.Length == 0 || resolved.Member.Length == 0)
            return null;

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

    private AauCardMetadata.Rule? SelectArchiveRule(string pack, string member)
    {
        AauCardMetadata.Rule? wildcard = null;
        foreach (var rule in _metadata.Rules)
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
        foreach (var rule in _metadata.Rules)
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

        return int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out int component) && component >= 0 && component < AauCardMetadata.TanComponentCount ? component : null;
    }

    private static bool IsTexture(string name)
    {
        return Path.GetExtension(name).ToLowerInvariant() is ".bmp" or ".tga" or ".png" or ".dds";
    }

    private static string ArchiveName(string archive)
    {
        return Path.GetFileNameWithoutExtension(archive.Replace('\\', '/'));
    }
}
