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
    private int _appearanceEnd;
    private byte[] _decoded = [];
    private string _hairHighlight = "";
    private string _leftEye = "";
    private string _rightEye = "";
    private string _eyeHighlight = "";

    internal static AauCardMetadata? Read(byte[] card, int previewLength, bool loadAssets = true)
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
            int decodedSize = overrides.ReadTags(reader);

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

    private int ReadTags(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        int decodedSize = 0;
        while (stream.Length - stream.Position >= TagBytes)
        {
            int tagStart = (int)stream.Position;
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
                    if (_assetVersion != SupportedVersion)
                    {
                        return 0;
                    }
                    break;
                case "AUSS":
                    // DEVIATION: AAU reads every appearance set; AAReborn stops at the first alternate. Reason: preserve alternate and script data as opaque card metadata.
                    if (!Encoding.Unicode.GetString(ReadBytes(reader, StyleNameBytes)).StartsWith(DefaultStyleName, StringComparison.Ordinal))
                        return decodedSize;

                    break;
                case "AUDS":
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
                    _leftEye = ReadText(reader);
                    _eyeTextureBlocks.Add(new(ExternalTextureKind.LeftEye, tagStart, (int)stream.Position));
                    ReferenceAsset(BlobKind.Eye, _leftEye);
                    break;
                case "EtRN":
                    _rightEye = ReadText(reader);
                    _eyeTextureBlocks.Add(new(ExternalTextureKind.RightEye, tagStart, (int)stream.Position));
                    ReferenceAsset(BlobKind.Eye, _rightEye);
                    break;
                case "EhXN":
                    _eyeHighlight = ReadText(reader);
                    _eyeTextureBlocks.Add(new(ExternalTextureKind.Highlight, tagStart, (int)stream.Position));
                    ReferenceAsset(BlobKind.Highlight, _eyeHighlight);
                    break;
                case "TnRd":
                    _tan = ReadText(reader);
                    ReferenceTan(_tan);
                    break;
                case "TanS":
                    Skip(reader, 1);
                    break;
                case "OlCl":
                    ReadOutlineColor(reader);
                    break;
                case "TnCl":
                    _tanColor = reader.ReadUInt32();
                    _hasTanColor = true;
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
                    ReadSubmeshRules(reader, shadow: false);
                    break;
                case "SMSH":
                    ReadSubmeshRules(reader, shadow: true);
                    break;
                case "EtLF":
                case "EtRF":
                case "EhXF":
                    int fileBytes = ReadCount(reader, MaximumDecodedBytes);
                    _hasInlineAssets |= fileBytes > 0;
                    Skip(reader, fileBytes);
                    break;
                case "File":
                    SkipFiles(reader);
                    break;
                default:
                    return decodedSize;
            }

            _appearanceEnd = (int)stream.Position;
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

    private void ReadModelRules(BinaryReader reader)
    {
        foreach (int _ in Rows(reader))
        {
            string archive = ReadText(reader);
            string member = ReadText(reader);
            string replacement = ReadText(reader);
            ReferenceAsset(BlobKind.Override, replacement);
            string input = ArchiveMemberPath(archive, member);
            var imported = new AauFileOverride(
                AauFileOverrideKind.ArchiveReplacement,
                input,
                replacement);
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
        string highlight = ReadText(reader);
        if (highlight.Length > 0)
        {
            string path = "hair_highlights/" + highlight;
            ReferenceAsset(BlobKind.Override, path);
        }
        _hairHighlight = highlight;
    }

    private void ReadOutlineColor(BinaryReader reader)
    {
        uint outline = reader.ReadUInt32();
        float outlineRed = (byte)outline / (float)byte.MaxValue;
        float outlineGreen = (byte)(outline >> 8) / (float)byte.MaxValue;
        float outlineBlue = (byte)(outline >> 16) / (float)byte.MaxValue;
        _outlines.Add(new("", "", "", new Color(outlineRed, outlineGreen, outlineBlue), OutlineRateScale));
    }

    private void ReadNamedFileRules(BinaryReader reader, AauFileOverrideKind kind)
    {
        foreach (int _ in Rows(reader))
        {
            string source = ReadText(reader);
            string target = ReadText(reader);
            ReferenceAsset(BlobKind.Override, target);
            var imported = new AauFileOverride(
                kind,
                source,
                target);
            _importedFileOverrides.Add(imported);
            if (source.Length == 0 || target.Length == 0)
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

    private void ReadRedirects(BinaryReader reader)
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
                AauFileOverrideKind.ArchiveRedirect,
                input,
                output);
            _importedFileOverrides.Add(imported);
            if (sourceMember.Length > 0)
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
