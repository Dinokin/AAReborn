using System.Buffers.Binary;
using System.Text;
using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int MaximumDecodedBytes = 256 * 1024 * 1024;
    private const int MaximumTextCharacters = 8192;
    internal const int TagBytes = sizeof(uint);
    internal const string DefaultStyleName = "(default)";
    private const int StyleNameBytes = 64;
    private const int MinimumTagStart = 16;
    internal const int TagPrefixBytes = 8;
    internal const int SupportedVersion = 3;
    private const int LegacyModuleVersion = 2;
    private const int MaximumRows = 65536;
    internal const float OutlineRateScale = 0.5f;

    private enum MetadataTag : uint
    {
        Vers = 0x56657273,
        AUSS = 0x41555353,
        AUDS = 0x41554453,
        Blob = 0x426c6f62,
        AOvT = 0x414f7654,
        HrHl = 0x4872486c,
        EtLN = 0x45744c4e,
        EtRN = 0x4574524e,
        EhXN = 0x4568584e,
        TnRd = 0x546e5264,
        TanS = 0x54616e53,
        OlCl = 0x4f6c436c,
        TnCl = 0x546e436c,
        HrRd = 0x48725264,
        HrA0 = 0x48724130,
        HrA1 = 0x48724131,
        HrA2 = 0x48724132,
        HrA3 = 0x48724133,
        Slds = 0x536c6473,
        OvrT = 0x4f767254,
        OOvr = 0x4f4f7672,
        ARdr = 0x41526472,
        BnTr = 0x426e5472,
        BnT2 = 0x426e5432,
        SMOL = 0x534d4f4c,
        SMSH = 0x534d5348,
        EtLF = 0x45744c46,
        EtRF = 0x45745246,
        EhXF = 0x45685846,
        File = 0x46696c65,
        TrGv = 0x54724776,
        Trgs = 0x54726773,
        TrMd = 0x54724d64,
        TrAt = 0x54724174
    }

    private enum BlobKind
    {
        Eye = 0,
        Highlight = 1,
        Override = 2
    }

    internal readonly record struct Blob(string Path, int DecodedOffset, int Length);

    internal readonly record struct Rule(string Archive, string Member, string Replacement);

    private readonly record struct TagRange(int Start, int End);

    private readonly List<Rule> _rules = [];
    private readonly List<AauFileOverride> _importedFileOverrides = [];
    private readonly Dictionary<string, List<string>> _textures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _objects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Blob> _blobs = new(StringComparer.OrdinalIgnoreCase);
    private int _parsedEnd;
    private byte[] _decoded = [];
    private string _hairHighlight = "";
    private string _leftEye = "";
    private string _rightEye = "";
    private string _eyeHighlight = "";
    private AauModuleReader? _moduleReader;
    private AauModuleCardData? _moduleData;
    private StyleWalk? _styleWalk;

    private bool SkipAppearance => _moduleReader is not null || (_styleWalk is { } walk && walk.RequestedIndex != walk.Index);
    private bool SkipAssets => _moduleReader is not null || _styleWalk is { RequestedIndex: EnumerateStyles };

    internal static AauCardMetadata? Read(byte[] card, int previewLength, bool loadAssets = true, int? styleIndex = null)
    {
        var requested = styleIndex is { } index ? new AauCardMetadata { _styleWalk = new(index) } : null;

        return ReadCard(card, previewLength, loadAssets, requested);
    }

    private static AauCardMetadata? ReadCard(byte[] card, int previewLength, bool loadAssets, AauCardMetadata? requested)
    {
        var tagStart = RosterCard.FindAauTags(card, previewLength);
        if (tagStart < MinimumTagStart)
            return null;

        var tagSizeOffset = tagStart - TagPrefixBytes;
        var tagSizeField = card.AsSpan(tagSizeOffset, sizeof(uint));
        var tagSize = BinaryPrimitives.ReadUInt32BigEndian(tagSizeField);
        if (tagSize > previewLength - tagStart - TagBytes)
            return null;

        try
        {
            var footer = RosterCard.ReadAssetFooter(card, previewLength);
            var overrides = requested ?? new AauCardMetadata();
            overrides._assetFooter = footer;

            var tagLength = (int)tagSize;
            using var stream = new MemoryStream(card, tagStart, tagLength, false);
            using var reader = new BinaryReader(stream);
            var decodedSize = overrides.ReadTags(reader);

            if (loadAssets && footer != null && footer.CompressedLength > 0)
            {
                if (decodedSize == 0 || overrides._blobs.Count == 0)
                    throw new InvalidDataException("Character card blob metadata is missing.");

                var blobOffset = footer.BlobStart;
                var compressed = card.AsSpan(blobOffset, footer.CompressedLength).ToArray();
                overrides._decoded = GD.Decompress(compressed, decodedSize, Godot.FileAccess.CompressionMode.Zstd);
                if (overrides._decoded.Length != decodedSize)
                    throw new InvalidDataException("Character card blob data is truncated.");
            }

            return overrides;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    internal static AauModuleCardData? ReadModuleData(byte[] card)
    {
        try
        {
            var chunk = RosterCard.AauChunkMemory(card, RosterCard.PreviewLength(card));
            if (chunk.IsEmpty)
                return null;

            var parsed = ReadProgramMetadata(chunk[TagPrefixBytes..^TagBytes]);

            return parsed._assetVersion is LegacyModuleVersion or SupportedVersion ? parsed._moduleData : null;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    private int ReadTags(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        var decodedSize = 0;
        while (stream.Length - stream.Position >= TagBytes)
        {
            var tagStart = (int)stream.Position;
            // AAUnlimited writes DWORD tags in little-endian byte order.
            var tag = (MetadataTag)reader.ReadUInt32();
            switch (tag)
            {
                case MetadataTag.Vers:
                    _assetVersion = reader.ReadInt32();
                    if (_assetVersion is not (LegacyModuleVersion or SupportedVersion))
                        return 0;

                    break;
                case MetadataTag.AUSS:
                    // DEVIATION: original walks every style; the default view stops at the first alternate. Reason: rendering the default only needs its own appearance data.
                    if (_moduleReader is not null)
                        Skip(reader, StyleNameBytes);
                    else if (_styleWalk is { } styles)
                        styles.ReadName(ReadStyleName(reader), tagStart);
                    else if (ReadStyleName(reader) != DefaultStyleName)
                        return decodedSize;

                    break;
                case MetadataTag.AUDS:
                    if (_styleWalk is { RequestedIndex: EnumerateStyles } catalog)
                        catalog.ReadNativeData(ReadBytes(reader, AauCardStyle.PackedBytes), tagStart);
                    else
                        Skip(reader, AauCardStyle.PackedBytes);

                    break;
                case MetadataTag.Blob:
                    decodedSize = ReadBlobs(reader, decodedSize);
                    break;
                case MetadataTag.AOvT:
                    ReadModelRules(reader);
                    TrackFileRules(reader, AauFileOverrideKind.ArchiveReplacement, tagStart);
                    break;
                case MetadataTag.HrHl:
                    ReadHairHighlight(reader);
                    break;
                case MetadataTag.EtLN:
                    ReadEyeTexture(reader, ExternalTextureKind.LeftEye, tagStart);
                    break;
                case MetadataTag.EtRN:
                    ReadEyeTexture(reader, ExternalTextureKind.RightEye, tagStart);
                    break;
                case MetadataTag.EhXN:
                    ReadEyeTexture(reader, ExternalTextureKind.Highlight, tagStart);
                    break;
                case MetadataTag.TnRd:
                    var tan = ReadAppearanceText(reader);
                    if (!SkipAppearance)
                    {
                        _tan = tan;
                        ReferenceTan(_tan);
                    }

                    break;
                case MetadataTag.TanS:
                    Skip(reader, 1);
                    break;
                case MetadataTag.OlCl:
                    ReadOutlineColor(reader);
                    break;
                case MetadataTag.TnCl:
                    var tanColor = reader.ReadUInt32();
                    if (!SkipAppearance)
                    {
                        _tanColor = tanColor;
                        _hasTanColor = true;
                    }

                    break;
                case MetadataTag.HrRd:
                    Skip(reader, sizeof(uint));
                    break;
                case MetadataTag.HrA0:
                case MetadataTag.HrA1:
                case MetadataTag.HrA2:
                case MetadataTag.HrA3:
                    ReadExtraHair(reader, (int)(tag - MetadataTag.HrA0));
                    break;
                case MetadataTag.Slds:
                    ReadSliders(reader, tagStart);
                    break;
                case MetadataTag.OvrT:
                    ReadNamedFileRules(reader, AauFileOverrideKind.TextureReplacement);
                    TrackFileRules(reader, AauFileOverrideKind.TextureReplacement, tagStart);
                    break;
                case MetadataTag.OOvr:
                    ReadNamedFileRules(reader, AauFileOverrideKind.ObjectReplacement);
                    TrackFileRules(reader, AauFileOverrideKind.ObjectReplacement, tagStart);
                    break;
                case MetadataTag.ARdr:
                    ReadRedirects(reader);
                    TrackFileRules(reader, AauFileOverrideKind.ArchiveRedirect, tagStart);
                    break;
                case MetadataTag.BnTr:
                    ReadLegacyBoneTransforms(reader);
                    break;
                case MetadataTag.BnT2:
                    ReadBoneTransforms(reader);
                    break;
                case MetadataTag.SMOL:
                    ReadSubmeshRules(reader, false);
                    break;
                case MetadataTag.SMSH:
                    ReadSubmeshRules(reader, true);
                    break;
                case MetadataTag.EtLF:
                case MetadataTag.EtRF:
                case MetadataTag.EhXF:
                    var fileBytes = ReadCount(reader, MaximumDecodedBytes);
                    _hasInlineAssets |= !SkipAppearance && fileBytes > 0;
                    Skip(reader, fileBytes);
                    break;
                case MetadataTag.File:
                    SkipFiles(reader);
                    break;
                case MetadataTag.TrGv when _moduleReader is not null:
                    var globals = _moduleReader.ReadGlobals();
                    if (!_moduleReader.DiscardPrograms)
                        _moduleData = (_moduleData ?? AauModuleCardData.Empty) with { Globals = globals };
                    TrackProgramTag(tagStart, stream);
                    break;
                case MetadataTag.Trgs when _moduleReader is not null:
                    _moduleReader.SkipStandaloneTriggers();
                    break;
                case MetadataTag.TrMd when _moduleReader is not null:
                    var modules = _moduleReader.ReadModules();
                    if (!_moduleReader.DiscardPrograms)
                        _moduleData = (_moduleData ?? AauModuleCardData.Empty) with { Modules = modules };
                    TrackProgramTag(tagStart, stream);
                    break;
                case MetadataTag.TrAt when _moduleReader is not null:
                    var cardStorage = _moduleReader.ReadCardStorage();
                    if (!_moduleReader.DiscardPrograms)
                        _moduleData = (_moduleData ?? AauModuleCardData.Empty) with { CardStorage = cardStorage };
                    break;
                default:
                    return decodedSize;
            }

            _parsedEnd = (int)stream.Position;
        }

        return decodedSize;
    }

    private int ReadBlobs(BinaryReader reader, int decodedSize)
    {
        for (int remaining = ReadCount(reader); remaining > 0; remaining--)
        {
            var storedBlobKind = reader.ReadInt32();
            var name = ReadText(reader, SkipAssets);
            var blobByteCount = reader.ReadUInt32();
            if (SkipAssets)
                continue;

            if (blobByteCount > MaximumDecodedBytes - decodedSize)
                throw new InvalidDataException("Invalid card blob extent.");

            var kind = (BlobKind)storedBlobKind;
            var path = AssetPath(kind, name);
            _assetReferences.Add(path);
            _blobs.TryAdd(path, new(path, decodedSize, (int)blobByteCount));

            decodedSize += (int)blobByteCount;
        }

        return decodedSize;
    }

    private void ReadModelRules(BinaryReader reader)
    {
        for (int remaining = ReadCount(reader); remaining > 0; remaining--)
        {
            var archive = ReadAppearanceText(reader);
            var member = ReadAppearanceText(reader);
            var replacement = ReadAppearanceText(reader);
            if (SkipAppearance)
                continue;

            ReferenceAsset(BlobKind.Override, replacement);
            var input = ArchiveMemberPath(archive, member);
            var imported = new AauFileOverride(AauFileOverrideKind.ArchiveReplacement, input, replacement);
            _importedFileOverrides.Add(imported);
            if (member.Length > 0 && replacement.Length > 0)
            {
                var rule = new Rule(archive, member, replacement);
                _rules.Add(rule);
            }
        }
    }

    private void ReadHairHighlight(BinaryReader reader)
    {
        var highlight = ReadAppearanceText(reader);
        if (SkipAppearance)
            return;

        if (highlight.Length > 0)
        {
            var path = "hair_highlights/" + highlight;
            ReferenceAsset(BlobKind.Override, path);
        }

        _hairHighlight = highlight;
    }

    private void ReadOutlineColor(BinaryReader reader)
    {
        var outline = reader.ReadUInt32();
        if (SkipAppearance)
            return;

        var outlineRed = (byte)outline / (float)byte.MaxValue;
        var outlineGreen = (byte)(outline >> 8) / (float)byte.MaxValue;
        var outlineBlue = (byte)(outline >> 16) / (float)byte.MaxValue;
        OutlineColor = new Color(outlineRed, outlineGreen, outlineBlue);
    }

    private void ReadNamedFileRules(BinaryReader reader, AauFileOverrideKind kind)
    {
        for (int remaining = ReadCount(reader); remaining > 0; remaining--)
        {
            var source = ReadAppearanceText(reader);
            var target = ReadAppearanceText(reader);
            if (SkipAppearance)
                continue;

            ReferenceAsset(BlobKind.Override, target);
            var imported = new AauFileOverride(kind, source, target);
            _importedFileOverrides.Add(imported);
            if (source.Length == 0 || target.Length == 0)
                continue;

            var rules = kind == AauFileOverrideKind.ObjectReplacement ? _objects : _textures;
            if (!rules.TryGetValue(source, out var targets))
            {
                targets = [];
                rules.Add(source, targets);
            }

            targets.Add(target);
        }
    }

    private void ReadRedirects(BinaryReader reader)
    {
        for (int remaining = ReadCount(reader); remaining > 0; remaining--)
        {
            var sourceArchive = ReadAppearanceText(reader);
            var sourceMember = ReadAppearanceText(reader);
            var targetArchive = ReadAppearanceText(reader);
            var targetMember = ReadAppearanceText(reader);
            if (SkipAppearance)
                continue;

            var input = ArchiveMemberPath(sourceArchive, sourceMember);
            var output = ArchiveMemberPath(targetArchive, targetMember);
            var imported = new AauFileOverride(AauFileOverrideKind.ArchiveRedirect, input, output);
            _importedFileOverrides.Add(imported);
            if (sourceMember.Length > 0)
            {
                var redirect = new Redirect(sourceArchive, sourceMember, targetArchive, targetMember);
                _redirects.Add(redirect);
            }
        }
    }

    private static string ArchiveMemberPath(string archive, string member)
    {
        return archive.Length == 0 ? member : $"{archive}/{member}";
    }

    private void SkipFiles(BinaryReader reader)
    {
        for (int remaining = ReadCount(reader); remaining > 0; remaining--)
        {
            Skip(reader, sizeof(uint));
            SkipText(reader, SkipAssets);
            var inlineFileByteCount = ReadCount(reader, MaximumDecodedBytes);
            _hasInlineAssets |= !SkipAssets && inlineFileByteCount > 0;
            Skip(reader, inlineFileByteCount);
        }
    }

    private static int ReadCount(BinaryReader reader, int maximum = MaximumRows)
    {
        var count = reader.ReadInt32();

        return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid card appearance count.");
    }

    private string ReadAppearanceText(BinaryReader reader)
    {
        return ReadText(reader, SkipAppearance);
    }

    private static string ReadText(BinaryReader reader, bool skip)
    {
        if (skip)
        {
            SkipText(reader, true);
            return "";
        }

        var bytes = ReadBytes(reader, ReadCount(reader, MaximumTextCharacters) * sizeof(char));

        return Encoding.Unicode.GetString(bytes).TrimEnd('\0');
    }

    private static void SkipText(BinaryReader reader, bool allowLongText = false)
    {
        int maximum = allowLongText ? int.MaxValue / sizeof(char) : MaximumTextCharacters;
        Skip(reader, ReadCount(reader, maximum) * sizeof(char));
    }

    private static byte[] ReadBytes(BinaryReader reader, int byteCount)
    {
        var bytes = reader.ReadBytes(byteCount);

        return bytes.Length == byteCount ? bytes : throw new EndOfStreamException();
    }

    private static void Skip(BinaryReader reader, int byteCount)
    {
        if (byteCount > reader.BaseStream.Length - reader.BaseStream.Position) throw new EndOfStreamException();

        reader.BaseStream.Position += byteCount;
    }

    internal IReadOnlyList<Rule> Rules => _rules;
    internal IReadOnlyList<AauFileOverride> ImportedFileOverrides => _importedFileOverrides;
    internal Color? OutlineColor { get; private set; }
    internal IReadOnlyDictionary<string, List<string>> Textures => _textures;
    internal IReadOnlyDictionary<string, List<string>> Objects => _objects;
    internal IReadOnlyDictionary<string, Blob> Blobs => _blobs;
    internal byte[] DecodedAssets => _decoded;
    internal string HairHighlight => _hairHighlight;
    internal string LeftEye => _leftEye;
    internal string RightEye => _rightEye;
    internal string EyeHighlight => _eyeHighlight;
    internal IReadOnlyList<Redirect> Redirects => _redirects;
    internal string Tan => _tan;
    internal bool HasTanColor => _hasTanColor;
    internal uint TanColor => _tanColor;
    internal IReadOnlyList<SubmeshOutlineRule> SubmeshOutlines => _submeshOutlines;
    internal IReadOnlyList<SubmeshShadowRule> SubmeshShadows => _submeshShadows;
    internal IReadOnlyDictionary<AauTransformSelector, AauSrt> FrameTransformRules => _frameTransformRules;
    internal IReadOnlyDictionary<AauTransformSelector, AauSrt> BoneTransformRules => _boneTransformRules;
    internal IReadOnlyCollection<string> AssetReferences => _assetReferences;
    internal bool HasInlineAssets => _hasInlineAssets;
    internal AauSliderValue[] SliderRecords => _sliderRecords;

    internal static void ValidateCardAssets(CharacterAppearanceSettings? appearance, CharacterEmbeddedAsset[] assets)
    {
        foreach (var rule in appearance?.FileOverrides ?? [])
        {
            if (rule is null || string.IsNullOrWhiteSpace(rule.InputPath) || string.IsNullOrWhiteSpace(rule.OutputPath) || rule.InputPath.Length > MaximumTextCharacters || rule.OutputPath.Length > MaximumTextCharacters) throw new InvalidDataException("Each file override needs an input path and an output path.");

            var input = rule.InputPath.Replace('\\', '/');
            var parts = input.Split('/');
            if (parts.Length > 2 || parts.Any(static part => part.Length == 0 || part is "." or ".." || part.Any(char.IsControl) || part.AsSpan().IndexOfAny("\0:*?\"<>|") >= 0))
                throw new InvalidDataException("Override input must be an archive/member path or a texture name.");

            var outputAssetPath = "override/" + rule.OutputPath;
            NormalizeAssetPath(outputAssetPath);
        }

        foreach (var asset in assets)
        {
            if (asset?.Bytes is null || string.IsNullOrEmpty(asset.Path))
                throw new InvalidDataException("Invalid embedded character asset.");

            NormalizeAssetPath(asset.Path);
        }
    }
}
