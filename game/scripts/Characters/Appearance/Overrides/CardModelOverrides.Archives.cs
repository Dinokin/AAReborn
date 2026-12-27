using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Textures;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed record ArchiveMember(string Pack, string Member);

internal sealed partial class CardModelOverrides
{
    private const string SkinTextureArchive = "jg2e03_00_00";

    private readonly ILookup<string, AauCardMetadata.Redirect>? _redirectsByMember;
    private readonly ILookup<string, AauCardMetadata.Rule>? _rulesByMember;

    internal ArchiveMember ResolveArchive(string pack, string member)
    {
        string archive = ArchiveName(pack);

        if (_redirectsByMember is null)
            return new ArchiveMember(archive, member);

        AauCardMetadata.Redirect? wildcard = null;

        foreach (AauCardMetadata.Redirect redirect in _redirectsByMember[member])
        {
            if (redirect.Archive.Length == 0)
                wildcard ??= redirect;
            else if (ArchiveName(redirect.Archive) == archive)
                return new ArchiveMember(ArchiveName(redirect.TargetArchive), redirect.TargetMember);
        }

        return wildcard is null ? new ArchiveMember(archive, member) : new ArchiveMember(ArchiveName(wildcard.TargetArchive), wildcard.TargetMember);
    }

    internal AssetFile? ReadArchive(string pack, string member, bool optional = false)
    {
        ArchiveMember resolved = ResolveArchive(pack, member);

        // AAU forwards empty redirect targets to the archive reader, making the original member unavailable.
        if (resolved.Pack.Length == 0 || resolved.Member.Length == 0)
            return null;

        if (resolved.Pack.Equals(SkinTextureArchive, StringComparison.OrdinalIgnoreCase) && TanName.Length > 0 && TryTanComponent(resolved.Member) is { } component)
            return ReadTan(component);

        AssetFile? overridden = ReadArchiveRule(resolved.Pack, resolved.Member, true) ?? ReadArchiveRule(resolved.Pack, resolved.Member, false);

        if (overridden is not null)
            return overridden with
            {
                IsReplacement = true
            };

        byte[]? global = CharacterTextureFormat.IsSupported(resolved.Member) ? Assets.Instance.ReadGlobalTexture(resolved.Member) : null;
        byte[]? bytes = global ?? Assets.Instance.ReadSharedMember(resolved.Pack, resolved.Member, optional);
        bool redirected = !resolved.Pack.Equals(ArchiveName(pack), StringComparison.OrdinalIgnoreCase) || !resolved.Member.Equals(member, StringComparison.OrdinalIgnoreCase);

        return bytes is null
            ? null
            : new AssetFile(resolved.Member, bytes)
            {
                IsReplacement = redirected
            };
    }

    private AssetFile? ReadArchiveRule(string pack, string member, bool exact)
    {
        if (_rulesByMember is null)
            return null;

        string? requestedArchive = null;

        foreach (AauCardMetadata.Rule rule in _rulesByMember[member])
        {
            if (exact != rule.Archive.Length > 0 || (exact && ArchiveName(rule.Archive) != (requestedArchive ??= ArchiveName(pack))))
                continue;

            if (ReadOverride(rule.Replacement) is { } bytes)
                return new AssetFile(rule.Replacement, bytes);
        }

        return null;
    }

    private static string ArchiveName(string archive) => Path.GetFileNameWithoutExtension(archive.Replace('\\', '/'));
}