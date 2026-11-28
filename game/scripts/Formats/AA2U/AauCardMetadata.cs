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
    private const string DefaultStyleName = "(default)\0";
    private const int StyleNameBytes = 64;
    private const int StyleDataBytes = 982;
    private const int MinimumTagStart = 16;
    internal const int TagPrefixBytes = 8;
    internal const int SupportedVersion = 3;
    private const int LegacyModuleVersion = 2;
    private const int MaximumRows = 65536;
    private const float OutlineRateScale = 0.5f;

    private enum BlobKind
    {
        Eye = 0,
        Highlight = 1,
        Override = 2
    }

    internal readonly record struct Blob(string Path, int DecodedOffset, int Length);

    internal readonly record struct Rule(string Archive, string Member, string Replacement);

    internal readonly record struct OutlineRule(string Model, string Frame, string Material, Color Color, float Rate);

    private readonly List<Rule> _rules = [];
    private readonly List<AauFileOverride> _importedFileOverrides = [];
    private readonly List<OutlineRule> _outlines = [];
    private readonly Dictionary<string, List<string>> _textures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _objects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Blob> _blobs = new(StringComparer.OrdinalIgnoreCase);
    private int _appearanceEnd;
    private byte[] _decoded = [];
    private string _hairHighlight = "";
    private string _leftEye = "";
    private string _rightEye = "";
    private string _eyeHighlight = "";
    private AauModuleReader? _moduleReader;
    private AauModuleCardData? _moduleData;
    private static readonly AauModuleCardData EmptyModuleData = new([], [], new Dictionary<string, AauValue>());
    private StyleWalk? _styleWalk;

    private bool SkipAppearance => _moduleReader is not null || (_styleWalk is { } walk && walk.RequestedIndex != walk.Index);
    private bool SkipAssets => _moduleReader is not null || _styleWalk is { RequestedIndex: EnumerateStyles };

    internal static AauCardMetadata? Read(byte[] card, int previewLength, bool loadAssets = true, int? styleIndex = null)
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
            var overrides = new AauCardMetadata();
            if (styleIndex is { } requested)
                overrides._styleWalk = new StyleWalk(requested);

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
            using var reader = OpenVersionedData(card);
            if (reader is null)
                return null;

            var metadata = new AauCardMetadata { _moduleReader = new AauModuleReader(reader) };
            metadata.ReadTags(reader);

            return metadata._assetVersion is LegacyModuleVersion or SupportedVersion ? metadata._moduleData : null;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    private static BinaryReader? OpenVersionedData(byte[] card)
    {
        var previewLength = RosterCard.PreviewLength(card);
        var preview = card.AsSpan(0, previewLength);
        var chunk = RosterCard.AauChunk(preview);
        if (chunk.IsEmpty || !chunk[TagPrefixBytes..^TagBytes].StartsWith("sreV"u8))
            return null;

        preview.Overlaps(chunk, out var chunkStart);

        return new BinaryReader(new MemoryStream(card, chunkStart + TagPrefixBytes, chunk.Length - PngChunkOverheadBytes, false));
    }

    private int ReadTags(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        var decodedSize = 0;
        while (stream.Length - stream.Position >= TagBytes)
        {
            var tagStart = (int)stream.Position;
            // AAUnlimited writes DWORD tags in little-endian byte order.
            var asciiEncoding = Encoding.ASCII;
            var tagBytes = reader.ReadBytes(TagBytes)
                .Reverse()
                .ToArray();
            var tag = asciiEncoding.GetString(tagBytes);
            switch (tag)
            {
                case "Vers":
                    _assetVersion = reader.ReadInt32();
                    if (_assetVersion != SupportedVersion && (_assetVersion != LegacyModuleVersion || (_moduleReader is null && _styleWalk is null)))
                        return 0;

                    break;
                case "AUSS":
                    // DEVIATION: AAU applies every appearance set; AAReborn's default appearance reader stops at the first alternate. Reason: preserve alternate styles as opaque card metadata in Creator.
                    if (_moduleReader is not null)
                        Skip(reader, StyleNameBytes);
                    else if (_styleWalk is { } styles)
                        styles.ReadName(Encoding.Unicode.GetString(ReadBytes(reader, StyleNameBytes)));
                    else if (!Encoding.Unicode.GetString(ReadBytes(reader, StyleNameBytes)).StartsWith(DefaultStyleName, StringComparison.Ordinal))
                        return decodedSize;

                    break;
                case "AUDS":
                    if (_styleWalk is { RequestedIndex: EnumerateStyles } catalog)
                        catalog.ReadNativeData(ReadBytes(reader, StyleDataBytes));
                    else
                        Skip(reader, StyleDataBytes);

                    break;
                case "Blob":
                    decodedSize = ReadBlobs(reader, decodedSize);
                    break;
                case "AOvT":
                    ReadModelRules(reader);
                    TrackFileRules(reader, AauFileOverrideKind.ArchiveReplacement, tagStart);
                    break;
                case "HrHl":
                    ReadHairHighlight(reader);
                    break;
                case "EtLN":
                    ReadEyeTexture(reader, ExternalTextureKind.LeftEye, tagStart);
                    break;
                case "EtRN":
                    ReadEyeTexture(reader, ExternalTextureKind.RightEye, tagStart);
                    break;
                case "EhXN":
                    ReadEyeTexture(reader, ExternalTextureKind.Highlight, tagStart);
                    break;
                case "TnRd":
                    var tan = ReadAppearanceText(reader);
                    if (!SkipAppearance)
                    {
                        _tan = tan;
                        ReferenceTan(_tan);
                    }

                    break;
                case "TanS":
                    Skip(reader, 1);
                    break;
                case "OlCl":
                    ReadOutlineColor(reader);
                    break;
                case "TnCl":
                    var tanColor = reader.ReadUInt32();
                    if (!SkipAppearance)
                    {
                        _tanColor = tanColor;
                        _hasTanColor = true;
                    }

                    break;
                case "HrRd":
                    Skip(reader, sizeof(uint));
                    break;
                case "HrA0":
                case "HrA1":
                case "HrA2":
                case "HrA3":
                    ReadExtraHair(reader, tag[3] - '0');
                    break;
                case "Slds":
                    ReadSliders(reader, tagStart);
                    break;
                case "OvrT":
                    ReadNamedFileRules(reader, AauFileOverrideKind.TextureReplacement);
                    TrackFileRules(reader, AauFileOverrideKind.TextureReplacement, tagStart);
                    break;
                case "OOvr":
                    ReadNamedFileRules(reader, AauFileOverrideKind.ObjectReplacement);
                    TrackFileRules(reader, AauFileOverrideKind.ObjectReplacement, tagStart);
                    break;
                case "ARdr":
                    ReadRedirects(reader);
                    TrackFileRules(reader, AauFileOverrideKind.ArchiveRedirect, tagStart);
                    break;
                case "BnTr":
                    ReadLegacyBoneTransforms(reader);
                    break;
                case "BnT2":
                    ReadBoneTransforms(reader);
                    break;
                case "SMOL":
                    ReadSubmeshRules(reader, false);
                    break;
                case "SMSH":
                    ReadSubmeshRules(reader, true);
                    break;
                case "EtLF":
                case "EtRF":
                case "EhXF":
                    var fileBytes = ReadCount(reader, MaximumDecodedBytes);
                    _hasInlineAssets |= !SkipAppearance && fileBytes > 0;
                    Skip(reader, fileBytes);
                    break;
                case "File":
                    SkipFiles(reader);
                    break;
                case "TrGv" when _moduleReader is not null:
                    _moduleData = (_moduleData ?? EmptyModuleData) with { Globals = _moduleReader.ReadGlobals() };
                    break;
                case "Trgs" when _moduleReader is not null:
                    _moduleReader.SkipStandaloneTriggers();
                    break;
                case "TrMd" when _moduleReader is not null:
                    _moduleData = (_moduleData ?? EmptyModuleData) with { Modules = _moduleReader.ReadModules() };
                    break;
                case "TrAt" when _moduleReader is not null:
                    _moduleData = (_moduleData ?? EmptyModuleData) with { CardStorage = _moduleReader.ReadCardStorage() };
                    break;
                default:
                    return decodedSize;
            }

            if (_moduleReader is null)
                _appearanceEnd = (int)stream.Position;
        }

        return decodedSize;
    }

    private int ReadBlobs(BinaryReader reader, int decodedSize)
    {
        foreach (var _ in Rows(reader))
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
            var normalizedName = name.Replace('\\', '/');
            var normalized = $"{kind}/{normalizedName}";
            var blob = new Blob(path, decodedSize, (int)blobByteCount);
            _blobs.TryAdd(normalized, blob);

            decodedSize += (int)blobByteCount;
        }

        return decodedSize;
    }

    private void ReadModelRules(BinaryReader reader)
    {
        foreach (var _ in Rows(reader))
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
        _outlines.Add(new OutlineRule("", "", "", new Color(outlineRed, outlineGreen, outlineBlue), OutlineRateScale));
    }

    private void ReadNamedFileRules(BinaryReader reader, AauFileOverrideKind kind)
    {
        foreach (var _ in Rows(reader))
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
        foreach (var _ in Rows(reader))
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
        foreach (var _ in Rows(reader))
        {
            Skip(reader, sizeof(uint));
            ReadText(reader, SkipAssets);
            var inlineFileByteCount = ReadCount(reader, MaximumDecodedBytes);
            _hasInlineAssets |= !SkipAssets && inlineFileByteCount > 0;
            Skip(reader, inlineFileByteCount);
        }
    }

    private static IEnumerable<int> Rows(BinaryReader reader)
    {
        var rowCount = ReadCount(reader);

        return Enumerable.Range(0, rowCount);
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

    private static string ReadText(BinaryReader reader, bool skip = false)
    {
        var textByteCount = ReadCount(reader, skip ? int.MaxValue / sizeof(char) : MaximumTextCharacters) * sizeof(char);
        if (skip)
        {
            Skip(reader, textByteCount);
            return "";
        }

        var bytes = ReadBytes(reader, textByteCount);

        return Encoding.Unicode.GetString(bytes).TrimEnd('\0');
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
    internal IReadOnlyList<OutlineRule> Outlines => _outlines;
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
            if (parts.Length > 2 || parts.Any(static part => part.Length == 0 || part is "." or ".." || part.Any(char.IsControl) || part.IndexOfAny(['\0', ':', '*', '?', '"', '<', '>', '|']) >= 0))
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
