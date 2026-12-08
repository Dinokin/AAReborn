using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Textures;
using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

internal readonly record struct AauTanEdits(string? Name, uint? Color);

internal sealed record ArchiveMember(string Pack, string Member);

internal sealed partial class CardModelOverrides
{
    private const string SkinTextureArchive = "jg2e03_00_00";
    private static readonly byte[] EmptyTan = Convert.FromHexString("424D7E000000000000007A0000006C0000000100000001000000010018000000000004000000130B0000130B00000000000000000000424752730000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000200000000000000000000000000000000000000");

    internal CharacterAppearanceSettings? Appearance
    {
        get; private set;
    }
    internal const uint DefaultTanColor = 0xff8c4b2a;
    internal AauTanEdits TanEdits { get; set; }
    private string TanName => TanEdits.Name ?? _metadata.Tan;
    internal uint CustomTanColor => TanEdits.Color ?? (_metadata.HasTanColor ? _metadata.TanColor : DefaultTanColor);

    internal void SetAppearance(CharacterAppearanceSettings? appearance)
    {
        Appearance = appearance;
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

    internal AssetFile? ReadArchive(string pack, string member, bool optional = false)
    {
        var resolved = ResolveArchive(pack, member);
        // AAU forwards empty redirect targets to the archive reader, making the original member unavailable.
        if (resolved.Pack.Length == 0 || resolved.Member.Length == 0)
            return null;

        if (resolved.Pack.Equals(SkinTextureArchive, StringComparison.OrdinalIgnoreCase) && TanName.Length > 0 && TryTanComponent(resolved.Member) is { } component)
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
        byte[]? global = CharacterTextureFormat.IsSupported(resolved.Member) ? Assets.Instance.ReadGlobalTexture(resolved.Member) : null;
        byte[]? bytes = global ?? Assets.Instance.ReadMember(resolved.Pack, resolved.Member, optional);
        bool redirected = !resolved.Pack.Equals(ArchiveName(pack), StringComparison.OrdinalIgnoreCase) ||
            !resolved.Member.Equals(member, StringComparison.OrdinalIgnoreCase);

        return bytes is null ? null : new AssetFile(resolved.Member, bytes) { IsReplacement = redirected };
    }

    internal AssetFile? ReadTan(int component)
    {
        if (TanName.Length == 0)
        {
            return null;
        }
        string stem = $"tan/{TanName}/{component.ToString("D2", CultureInfo.InvariantCulture)}";
        foreach (string extension in CharacterTextureFormat.Extensions)
        {
            string path = stem + extension;
            if (ReadOverride(path, optional: true) is { } bytes)
                return new AssetFile(path, bytes);
        }

        return new AssetFile(stem + ".bmp", EmptyTan);
    }

    private AssetFile? ReadArchiveRule(string pack, string member, bool exact)
    {
        string? requestedArchive = null;
        foreach (var rule in _metadata.Rules)
        {
            if (rule.Member != member || exact != (rule.Archive.Length > 0) || exact && ArchiveName(rule.Archive) != (requestedArchive ??= ArchiveName(pack)))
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
        if (!extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out int component) && component >= 0 && component < AauCardMetadata.TanComponentCount ? component : null;
    }

    private static string ArchiveName(string archive)
    {
        return Path.GetFileNameWithoutExtension(archive.Replace('\\', '/'));
    }
}
