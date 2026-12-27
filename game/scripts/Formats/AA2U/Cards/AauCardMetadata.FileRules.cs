using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed partial class AauCardMetadata
{
    private const int MinimumArchiveReplacementBytes = 3 * TextLengthBytes;
    private const int MinimumFileRuleBytes = 2 * TextLengthBytes;
    private const int MinimumRedirectBytes = 4 * TextLengthBytes;
    private readonly List<AauFileOverride> _importedFileOverrides = [];
    private readonly Dictionary<string, List<string>> _objects = new(StringComparer.Ordinal);
    private readonly List<Redirect> _redirects = [];
    private readonly List<Rule> _rules = [];
    private readonly Dictionary<string, List<string>> _textures = new(StringComparer.Ordinal);

    private AauFileOverrideKind? _editedFileKind;
    private List<TagRange>? _fileRuleBlocks;

    internal IReadOnlyList<Rule> Rules => _rules;
    internal IReadOnlyList<AauFileOverride> ImportedFileOverrides => _importedFileOverrides;
    internal IReadOnlyDictionary<string, List<string>> Textures => _textures;
    internal IReadOnlyDictionary<string, List<string>> Objects => _objects;
    internal IReadOnlyList<Redirect> Redirects => _redirects;

    private void TrackFileRules(BinaryReader reader, AauFileOverrideKind kind, int start)
    {
        if (kind == _editedFileKind && !SkipAppearance)
            (_fileRuleBlocks ??= []).Add(new TagRange(start, (int)reader.BaseStream.Position));
    }

    internal static byte[] RewriteFileRules(byte[] card, AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        int preview = RosterCard.PreviewLength(card);
        ReadOnlyMemory<byte> original = AauCardEnvelope.AauChunkMemory(card, preview);

        var edit = new AauCardMetadata
        {
            _editedFileKind = kind
        };

        AauCardMetadata? parsed = original.IsEmpty ? edit : ReadCard(card, preview, AssetLoadingMode.Skip, edit);

        if (parsed is null || (!original.IsEmpty && parsed._metadataVersion is not (LegacyModuleVersion or SupportedVersion)))
            throw new InvalidDataException("Could not edit AA2U file rules.");

        ReadOnlyMemory<byte> metadata = original.IsEmpty ? NewMetadata() : original[TagPrefixBytes..^TagBytes];
        ReadOnlyMemory<byte> rewritten = parsed.ReplaceRuleBlocks(metadata, kind, rules);

        return ReplaceMetadata(card, preview, rewritten.Span);
    }

    private ReadOnlyMemory<byte> ReplaceRuleBlocks(ReadOnlyMemory<byte> metadata, AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        int insert = _fileRuleBlocks?[0].Start ?? (_parsedEnd == 0 ? metadata.Length : _parsedEnd);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(metadata.Span[..insert]);

        if (rules.Count > 0)
            WriteFileRules(writer, kind, rules);

        int copied = insert;

        if (_fileRuleBlocks is not null)
            foreach (TagRange block in _fileRuleBlocks)
            {
                writer.Write(metadata.Span[copied..block.Start]);
                copied = block.End;
            }

        writer.Write(metadata.Span[copied..]);

        return stream.GetBuffer().AsMemory(0, (int)stream.Length);
    }

    private static void WriteFileRules(BinaryWriter writer, AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        ReadOnlySpan<byte> tag = kind switch
        {
            AauFileOverrideKind.ArchiveReplacement => "TvOA"u8,
            AauFileOverrideKind.TextureReplacement => "TrvO"u8,
            AauFileOverrideKind.ObjectReplacement => "rvOO"u8,
            AauFileOverrideKind.ArchiveRedirect => "rdRA"u8,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        writer.Write(tag);
        writer.Write(rules.Count);

        foreach (AauFileOverride rule in rules)
        {
            switch (kind)
            {
                case AauFileOverrideKind.ArchiveReplacement:
                    WriteArchivePath(writer, rule.InputPath);
                    WriteAauText(writer, rule.OutputPath);

                    break;
                case AauFileOverrideKind.ArchiveRedirect:
                    WriteArchivePath(writer, rule.InputPath);
                    WriteArchivePath(writer, rule.OutputPath);

                    break;
                case AauFileOverrideKind.TextureReplacement:
                case AauFileOverrideKind.ObjectReplacement:
                    WriteAauText(writer, rule.InputPath);
                    WriteAauText(writer, rule.OutputPath);

                    break;
            }
        }
    }

    private static void WriteArchivePath(BinaryWriter writer, string text)
    {
        ArchiveRulePath path = SplitArchivePath(text);
        WriteAauText(writer, path.Archive);
        WriteAauText(writer, path.Member);
    }

    private static ArchiveRulePath SplitArchivePath(string text)
    {
        int separator = text.LastIndexOf('/');

        return separator < 0 ? new ArchiveRulePath("", text) : new ArchiveRulePath(text[..separator], text[(separator + 1)..]);
    }

    private void ReadArchiveReplacements(BinaryReader reader)
    {
        for (int remaining = ReadCount(reader, MinimumArchiveReplacementBytes); remaining > 0; remaining--)
        {
            string archive = ReadAppearanceText(reader);
            string member = ReadAppearanceText(reader);
            string replacement = ReadAppearanceText(reader);

            if (SkipAppearance)
                continue;

            ReferenceAsset(BlobKind.Override, replacement);
            string input = ArchiveMemberPath(archive, member);
            var imported = new AauFileOverride(AauFileOverrideKind.ArchiveReplacement, input, replacement);
            _importedFileOverrides.Add(imported);

            if (member.Length > 0 && replacement.Length > 0)
            {
                var rule = new Rule(archive, member, replacement);
                _rules.Add(rule);
            }
        }
    }

    private void ReadNamedFileRules(BinaryReader reader, AauFileOverrideKind kind)
    {
        for (int remaining = ReadCount(reader, MinimumFileRuleBytes); remaining > 0; remaining--)
        {
            string source = ReadAppearanceText(reader);
            string target = ReadAppearanceText(reader);

            if (SkipAppearance)
                continue;

            ReferenceAsset(BlobKind.Override, target);
            var imported = new AauFileOverride(kind, source, target);
            _importedFileOverrides.Add(imported);

            if (source.Length == 0 || target.Length == 0)
                continue;

            Dictionary<string, List<string>> rules = kind == AauFileOverrideKind.ObjectReplacement ? _objects : _textures;

            if (!rules.TryGetValue(source, out List<string>? targets))
            {
                targets = [];
                rules.Add(source, targets);
            }

            targets.Add(target);
        }
    }

    private void ReadRedirects(BinaryReader reader)
    {
        for (int remaining = ReadCount(reader, MinimumRedirectBytes); remaining > 0; remaining--)
        {
            string sourceArchive = ReadAppearanceText(reader);
            string sourceMember = ReadAppearanceText(reader);
            string targetArchive = ReadAppearanceText(reader);
            string targetMember = ReadAppearanceText(reader);

            if (SkipAppearance)
                continue;

            string input = ArchiveMemberPath(sourceArchive, sourceMember);
            string output = ArchiveMemberPath(targetArchive, targetMember);
            var imported = new AauFileOverride(AauFileOverrideKind.ArchiveRedirect, input, output);
            _importedFileOverrides.Add(imported);

            if (sourceMember.Length > 0)
            {
                var redirect = new Redirect(sourceArchive, sourceMember, targetArchive, targetMember);
                _redirects.Add(redirect);
            }
        }
    }

    private static string ArchiveMemberPath(string archive, string member) => archive.Length == 0 ? member : $"{archive}/{member}";

    private readonly record struct ArchiveRulePath(string Archive, string Member);

    internal sealed record Redirect(string Archive, string Member, string TargetArchive, string TargetMember);

    internal readonly record struct Rule(string Archive, string Member, string Replacement);
}