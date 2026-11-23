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
    internal const string DefaultStyle = "(default)";
    private const int DefaultStyleBytes = 64;
    private const int StyleDataBytes = 982;
    private const int MinimumTagStart = 16;
    internal const int TagPrefixBytes = 8;
    internal const int SupportedVersion = 3;
    private const int MaximumRows = 65536;
    private const int ColorChannelBits = 8;
    private const float OutlineRateScale = 0.5f;
    private enum BlobKind
    {
        Eye = 0,
        Highlight = 1,
        Override = 2
    }

    internal readonly record struct Blob(string Path, int DecodedOffset, int Length);
    internal readonly record struct Rule(string Archive, string Member, string Replacement);
    internal readonly record struct OutlineRule(
        string Model,
        string Frame,
        string Material,
        Color Color,
        float Rate);
    private readonly List<Rule> _rules = [];
    private readonly List<AauFileOverride> _importedFileOverrides = [];
    private readonly List<OutlineRule> _outlines = [];
    private readonly Dictionary<string, List<string>> _textures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _objects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Blob> _blobs = new(StringComparer.OrdinalIgnoreCase);
    private byte[] _decoded = [];
    private string _hairHighlight = "";
    private string _leftEye = "";
    private string _rightEye = "";
    private string _eyeHighlight = "";

    internal static AauCardMetadata? Read(byte[] card, int previewLength)
    {
        return ReadStyle(card, previewLength, 0);
    }

    internal static AauCardMetadata? ReadStyle(byte[] card, int previewLength, int styleIndex, bool loadAssets = true)
    {
        int tagStart = RosterCard.FindAauTags(card, previewLength);
        if (tagStart < MinimumTagStart)
        {
            return null;
        }

        int tagSizeOffset = (int)tagStart - TagPrefixBytes;
        var tagSizeField = card.AsSpan(tagSizeOffset, sizeof(uint));
        uint tagSize = BinaryPrimitives.ReadUInt32BigEndian(tagSizeField);
        if (tagSize > previewLength - tagStart - TagBytes)
        {
            return null;
        }

        try
        {
            var footer = RosterCard.ReadAssetFooter(card, previewLength);
            var overrides = new AauCardMetadata();
            int tagOffset = (int)tagStart;
            int tagLength = (int)tagSize;
            using var stream = new MemoryStream(
                card,
                tagOffset,
                tagLength,
                writable: false);
            using var reader = new BinaryReader(stream);
            int decodedSize = overrides.ReadTags(reader, styleIndex);
            if (styleIndex < 0 || styleIndex >= overrides.Styles.Count)
                return Read(card, previewLength);

            if (loadAssets && footer is { } layout && layout.CompressedLength > 0)
            {
                if (decodedSize == 0 || overrides._blobs.Count == 0)
                {
                    throw new InvalidDataException("Character card blob metadata is missing.");
                }
                int blobOffset = layout.BlobStart;
                byte[] compressed = card.AsSpan(blobOffset, layout.CompressedLength).ToArray();
                overrides._decoded = GD.Decompress(compressed,
                    decodedSize, Godot.FileAccess.CompressionMode.Zstd);
                if (overrides._decoded.Length != decodedSize)
                {
                    throw new InvalidDataException("Character card blob data is truncated.");
                }
            }

            return overrides;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    private int ReadTags(BinaryReader reader, int styleIndex, AauCardPrograms? programs = null)
    {
        var stream = reader.BaseStream;
        int decodedSize = 0;
        int currentStyle = 0;
        while (stream.Length - stream.Position >= TagBytes)
        {
            int tagStart = (int)stream.Position;
            bool selectedStyle = currentStyle == styleIndex;
            // AAUnlimited writes DWORD tags in little-endian byte order.
            global::System.Text.Encoding asciiEncoding = Encoding.ASCII;
            byte[] tagBytes = reader.ReadBytes(TagBytes)
                .Reverse()
                .ToArray();
            var tag = asciiEncoding.GetString(tagBytes);
            switch (tag)
            {
                case "Vers":
                    _assetVersion = reader.ReadInt32();
                    if (_assetVersion != SupportedVersion && (programs is null || _assetVersion != LegacyProgramVersion))
                    {
                        return 0;
                    }
                    AdvanceStylePreamble(currentStyle, tagStart, (int)stream.Position);

                    break;
                case "AUSS":
                    byte[] styleBytes = ReadBytes(reader, DefaultStyleBytes);
                    string name = ReadStyleName(styleBytes);
                    int contentStart = (int)stream.Position;
                    if (name != DefaultStyle)
                    {
                        _styles.Add(new AauStyle(name, ContentOffset: contentStart));
                        currentStyle = _styles.Count - 1;
                    }
                    else if (currentStyle == 0)
                    {
                        _styles[0] = _styles[0] with
                        {
                            ContentOffset = contentStart
                        };
                    }
                    break;
                case "AUDS":
                    int position = (int)stream.Position;
                    byte[] data = ReadBytes(reader, StyleDataBytes);
                    _styles[currentStyle] = _styles[currentStyle] with
                    {
                        Data = data,
                        MetadataOffset = position
                    };
                    break;
                case "Blob":
                    decodedSize = ReadBlobs(reader, decodedSize);
                    AdvanceStylePreamble(currentStyle, tagStart, (int)stream.Position);
                    break;
                case "AOvT":
                    ReadModelRules(reader, currentStyle, selectedStyle);
                    TrackFileRules(reader, currentStyle, AauFileOverrideKind.ArchiveReplacement, tagStart);
                    break;
                case "HrHl":
                    ReadHairHighlight(reader, selectedStyle);
                    break;
                case "EtLN":
                    string leftEye = ReadText(reader);
                    _eyeTextureBlocks.Add(new(currentStyle, ExternalTextureKind.LeftEye, tagStart, (int)stream.Position));
                    ReferenceAsset(BlobKind.Eye, leftEye);
                    if (selectedStyle)
                    {
                        _leftEye = leftEye;
                    }
                    break;
                case "EtRN":
                    string rightEye = ReadText(reader);
                    _eyeTextureBlocks.Add(new(currentStyle, ExternalTextureKind.RightEye, tagStart, (int)stream.Position));
                    ReferenceAsset(BlobKind.Eye, rightEye);
                    if (selectedStyle)
                    {
                        _rightEye = rightEye;
                    }
                    break;
                case "EhXN":
                    string eyeHighlight = ReadText(reader);
                    _eyeTextureBlocks.Add(new(currentStyle, ExternalTextureKind.Highlight, tagStart, (int)stream.Position));
                    ReferenceAsset(BlobKind.Highlight, eyeHighlight);
                    if (selectedStyle)
                    {
                        _eyeHighlight = eyeHighlight;
                    }
                    break;
                case "TnRd":
                    string tan = ReadText(reader);
                    ReferenceTan(tan);
                    if (selectedStyle)
                    {
                        _tan = tan;
                    }
                    break;
                case "TanS":
                    Skip(reader, 1);
                    break;
                case "OlCl":
                    ReadOutlineColor(reader, selectedStyle);
                    break;
                case "TnCl":
                    uint colorRef = reader.ReadUInt32();
                    if (selectedStyle)
                    {
                        _tanColor = BinaryPrimitives.ReverseEndianness(colorRef) >> ColorChannelBits;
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
                    ReadExtraHair(reader, tag[3] - '0', selectedStyle);
                    break;
                case "Slds":
                    ReadSliders(reader, currentStyle, selectedStyle, tagStart);
                    break;
                case "OvrT":
                    ReadNamedFileRules(reader, currentStyle, selectedStyle, AauFileOverrideKind.TextureReplacement);
                    TrackFileRules(reader, currentStyle, AauFileOverrideKind.TextureReplacement, tagStart);
                    break;
                case "OOvr":
                    ReadNamedFileRules(reader, currentStyle, selectedStyle, AauFileOverrideKind.ObjectReplacement);
                    TrackFileRules(reader, currentStyle, AauFileOverrideKind.ObjectReplacement, tagStart);
                    break;
                case "ARdr":
                    ReadRedirects(reader, currentStyle, selectedStyle);
                    TrackFileRules(reader, currentStyle, AauFileOverrideKind.ArchiveRedirect, tagStart);
                    break;
                case "BnTr":
                    ReadLegacyBoneTransforms(reader);
                    break;
                case "BnT2":
                    ReadBoneTransforms(reader, selectedStyle);
                    break;
                case "SMOL":
                    ReadSubmeshRules(reader, selectedStyle, shadow: false);
                    break;
                case "SMSH":
                    ReadSubmeshRules(reader, selectedStyle, shadow: true);
                    break;
                case "EtLF":
                case "EtRF":
                case "EhXF":
                    int fileBytes = ReadCount(reader, MaximumDecodedBytes);
                    _hasInlineAssets |= fileBytes > 0;
                    Skip(reader, fileBytes);
                    break;
                case "TrGv":
                case "Trgs":
                case "TrMd":
                case "TrAt":
                    if (programs is null || _assetVersion is not (LegacyProgramVersion or SupportedVersion))
                        return decodedSize;

                    _programBlocks.Add(AauModuleFormat.ReadCardProgramTag(reader, tag, programs));
                    continue;

                case "File":
                    SkipFiles(reader);
                    break;
                default:
                    return decodedSize;
            }

            _styleInsertionOffsets[currentStyle] = (int)stream.Position;
        }

        return decodedSize;
    }

    private int ReadBlobs(BinaryReader reader, int decodedSize)
    {
        foreach (int _ in Rows(reader))
        {
            int storedBlobKind = reader.ReadInt32();
            string name = ReadText(reader);
            uint blobByteCount = reader.ReadUInt32();
            if (blobByteCount > MaximumDecodedBytes - decodedSize)
            {
                throw new InvalidDataException("Invalid card blob extent.");
            }

            BlobKind kind = (BlobKind)storedBlobKind;
            string path = AssetPath(kind, name);
            _assetReferences.Add(path);
            string normalizedName = name.Replace('\\', '/');
            string normalized = $"{kind}/{normalizedName}";
            var blob = new Blob(path, decodedSize, (int)blobByteCount);
            _blobs.TryAdd(normalized, blob);

            decodedSize += (int)blobByteCount;
        }

        return decodedSize;
    }

    private void ReadModelRules(BinaryReader reader, int styleIndex, bool selectedStyle)
    {
        foreach (int _ in Rows(reader))
        {
            string archive = ReadText(reader);
            string member = ReadText(reader);
            string replacement = ReadText(reader);
            ReferenceAsset(BlobKind.Override, replacement);
            string input = ArchiveMemberPath(archive, member);
            var imported = new AauFileOverride(
                _styles[styleIndex].Name,
                AauFileOverrideKind.ArchiveReplacement,
                input,
                replacement,
                styleIndex);
            _importedFileOverrides.Add(imported);
            if (selectedStyle && member.Length > 0 && replacement.Length > 0)
            {
                var rule = new Rule(archive, member, replacement);
                _rules.Add(rule);
            }
        }
    }

    private void ReadHairHighlight(BinaryReader reader, bool selectedStyle)
    {
        string highlight = ReadText(reader);
        if (highlight.Length > 0)
        {
            string path = "hair_highlights/" + highlight;
            ReferenceAsset(BlobKind.Override, path);
        }
        if (selectedStyle)
        {
            _hairHighlight = highlight;
        }
    }

    private void ReadOutlineColor(BinaryReader reader, bool selectedStyle)
    {
        uint outline = reader.ReadUInt32();
        if (selectedStyle)
        {
            global::System.Collections.Generic.List<OutlineRule> outlineRules = _outlines;
            float outlineRed = (byte)outline / (float)byte.MaxValue;
            float outlineGreen = (byte)(outline >> 8) / (float)byte.MaxValue;
            float outlineBlue = (byte)(outline >> 16) / (float)byte.MaxValue;
            global::Godot.Color outlineColor = new Color(outlineRed,
                outlineGreen, outlineBlue);
            OutlineRule globalOutlineRule = new(
                "",
                "",
                "",
                outlineColor,
                OutlineRateScale);
            outlineRules.Add(globalOutlineRule);
        }
    }

    private void ReadNamedFileRules(BinaryReader reader, int styleIndex, bool selectedStyle, AauFileOverrideKind kind)
    {
        foreach (int _ in Rows(reader))
        {
            string source = ReadText(reader);
            string target = ReadText(reader);
            ReferenceAsset(BlobKind.Override, target);
            var imported = new AauFileOverride(
                _styles[styleIndex].Name,
                kind,
                source,
                target,
                styleIndex);
            _importedFileOverrides.Add(imported);
            if (!selectedStyle || source.Length == 0 || target.Length == 0)
            {
                continue;
            }

            var rules = kind == AauFileOverrideKind.ObjectReplacement ? _objects : _textures;
            if (!rules.TryGetValue(source, out var targets))
            {
                targets = [];
                rules.Add(source, targets);
            }
            targets.Add(target);
        }
    }

    private void ReadRedirects(BinaryReader reader, int styleIndex, bool selectedStyle)
    {
        foreach (int _ in Rows(reader))
        {
            string sourceArchive = ReadText(reader);
            string sourceMember = ReadText(reader);
            string targetArchive = ReadText(reader);
            string targetMember = ReadText(reader);
            string input = ArchiveMemberPath(sourceArchive, sourceMember);
            string output = ArchiveMemberPath(targetArchive, targetMember);
            var imported = new AauFileOverride(
                _styles[styleIndex].Name,
                AauFileOverrideKind.ArchiveRedirect,
                input,
                output,
                styleIndex);
            _importedFileOverrides.Add(imported);
            if (selectedStyle && sourceMember.Length > 0 && targetArchive.Length > 0 && targetMember.Length > 0)
            {
                var redirect = new Redirect(
                    sourceArchive,
                    sourceMember,
                    targetArchive,
                    targetMember);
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
        foreach (int _ in Rows(reader))
        {
            Skip(reader, sizeof(uint));
            ReadText(reader);
            global::System.IO.BinaryReader inlineFileReader = reader;
            int inlineFileByteCount = ReadCount(reader, MaximumDecodedBytes);
            _hasInlineAssets |= inlineFileByteCount > 0;
            Skip(inlineFileReader, inlineFileByteCount);
        }
    }

    private static IEnumerable<int> Rows(BinaryReader reader)
    {
        int rowCount = ReadCount(reader);

        return Enumerable.Range(0, rowCount);
    }

    private static int ReadCount(BinaryReader reader, int maximum = MaximumRows)
    {
        int count = reader.ReadInt32();

        return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid card appearance count.");
    }

    private static string ReadText(BinaryReader reader)
    {
        int textByteCount = ReadCount(reader, MaximumTextCharacters) * sizeof(char);
        byte[] bytes = ReadBytes(reader, textByteCount);

        return Encoding.Unicode.GetString(bytes).TrimEnd('\0');
    }

    private static byte[] ReadBytes(BinaryReader reader, int byteCount)
    {
        byte[] bytes = reader.ReadBytes(byteCount);

        return bytes.Length == byteCount ? bytes : throw new EndOfStreamException();
    }

    private static void Skip(BinaryReader reader, int byteCount)
    {
        if (byteCount > reader.BaseStream.Length - reader.BaseStream.Position)
        {
            throw new EndOfStreamException();
        }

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
            if (rule is null || string.IsNullOrWhiteSpace(rule.InputPath) || string.IsNullOrWhiteSpace(rule.OutputPath) || rule.InputPath.Length > MaximumTextCharacters || rule.OutputPath.Length > MaximumTextCharacters)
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
            string outputAssetPath = "override/" + rule.OutputPath;
            NormalizeAssetPath(outputAssetPath);
        }
        foreach (var asset in assets)
        {
            if (asset is null || asset.Bytes is null || string.IsNullOrEmpty(asset.Path))
            {
                throw new InvalidDataException("Invalid embedded character asset.");
            }
            NormalizeAssetPath(asset.Path);
        }
    }
}
