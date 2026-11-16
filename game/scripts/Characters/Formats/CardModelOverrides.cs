using System.Buffers.Binary;
using System.Text;
using Godot;

internal sealed partial class CardModelOverrides
{
    private const int FooterBytes = 20;
    private const int MaximumDecodedBytes = 256 * 1024 * 1024;
    private const int MaximumTextCharacters = 8192;
    private const int TagBytes = sizeof(uint);
    private const int DefaultStyleBytes = 64;
    private const int StyleDataBytes = 982;
    private const int VectorBytes = 3 * sizeof(float);
    private const int MatrixBytes = 16 * sizeof(float);
    private const int ExtendedBoneTransformBytes = 36;
    private const int FooterMarkerBytes = 8;
    private const int FooterTagOffset = 12;
    private const int FooterBlobOffset = 8;
    private const int MinimumTagStart = 16;
    private const int TagPrefixBytes = 8;
    private const int SupportedVersion = 3;
    private const int OutlineWordCount = 4;
    private const int MaximumRows = 65536;
    private const float OutlineRateScale = 0.5f;
    private enum BlobKind
    {
        Eye = 0,
        Highlight = 1,
        Override = 2
    }

    private readonly record struct Blob(string Path, int Offset, int Length);
    private readonly record struct Rule(string Archive, string Member, string Replacement);
    private readonly record struct OutlineRule(
        string Model,
        string Frame,
        string Material,
        Color Color,
        float Rate);
    private readonly List<Rule> _rules = [];
    private readonly List<OutlineRule> _outlines = [];
    private readonly Dictionary<string, string> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Blob> _blobs = new(StringComparer.OrdinalIgnoreCase);
    private byte[] _decoded = [];
    private string _hairHighlight = "";
    private string _leftEye = "";
    private string _rightEye = "";
    private string _eyeHighlight = "";

    public static CardModelOverrides? Read(byte[] card, int previewLength)
    {
        int tagStart = FindTags(card, previewLength);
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
            var footer = ReadAssetFooter(card, previewLength);
            var result = new CardModelOverrides();
            int tagOffset = (int)tagStart;
            int tagLength = (int)tagSize;
            using var stream = new MemoryStream(
                card,
                tagOffset,
                tagLength,
                writable: false);
            using var reader = new BinaryReader(stream);
            int decodedSize = result.ReadTags(reader);
            if (footer is { } layout && layout.BlobStart < card.Length - FooterBytes)
            {
                if (decodedSize == 0 || result._blobs.Count == 0)
                {
                    throw new InvalidDataException("Character card blob metadata is missing.");
                }
                int blobOffset = layout.BlobStart;
                int blobLength = card.Length - FooterBytes - blobOffset;
                byte[] compressed = card.AsSpan(blobOffset, blobLength).ToArray();
                result._decoded = GD.Decompress(compressed,
                    decodedSize, Godot.FileAccess.CompressionMode.Zstd);
                if (result._decoded.Length != decodedSize)
                {
                    throw new InvalidDataException("Character card blob data is truncated.");
                }
            }

            return result;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    public byte[]? Find(string archive, string member)
    {
        return FindFile(archive, member)?.Bytes;
    }

    internal AssetFile? FindFile(string archive, string member)
    {
        return ReadEditedOverride(archive, member) ?? ReadArchiveRule(archive, member, true) ?? ReadArchiveRule(archive, member, false);
    }

    public AssetFile? FindTexture(string name)
    {
        var edited = ReadEditedOverride(null, name);
        if (edited is not null)
        {
            return edited;
        }
        if (Appearance?.BodyStyle is { } style && IsBodyTexture(name))
        {
            if (style.Length == 0)
            {
                return null;
            }
            return ReadBodyStyle(style, name);
        }

        if (!_textures.TryGetValue(name, out var target) || ReadOverride(target) is not { } bytes)
        {
            return null;
        }

        return new AssetFile(target, bytes);
    }

    public AssetFile? FindHairHighlight()
    {
        if (_hairHighlight.Length == 0)
        {
            return null;
        }
        string name = "hair_highlights\\" + _hairHighlight;
        byte[]? bytes = ReadOverride(name);

        return bytes is null ? null : new AssetFile(_hairHighlight, bytes);
    }

    internal string EyeTextureName(ExternalTextureKind kind)
    {
        return kind switch
        {
            ExternalTextureKind.LeftEye => _leftEye,
            ExternalTextureKind.RightEye => _rightEye,
            ExternalTextureKind.Highlight => _eyeHighlight,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal AssetFile? FindEyeTexture(ExternalTextureKind kind)
    {
        string name = EyeTextureName(kind);
        if (name.Length == 0)
        {
            return null;
        }
        var edited = ReadEditedOverride(null, name);
        if (edited is not null)
        {
            return edited;
        }

        string folder = kind == ExternalTextureKind.Highlight ? "hilight" : "eye";
        string path = $"texture/{folder}/{name}";
        byte[]? bytes = ReadLooseAsset(path);

        return bytes is null ? null : new AssetFile(name, bytes);
    }

    internal void UseNativeEyeTextures(bool texture, bool highlight)
    {
        if (texture)
        {
            _leftEye = "";
            _rightEye = "";
        }

        if (highlight)
        {
            _eyeHighlight = "";
        }
    }

    public XxOutline? Outline(
        string model,
        string frame,
        string material,
        XxOutline? original)
    {
        if (original is not { } value)
        {
            return null;
        }

        foreach (var rule in _outlines)
        {
            if (Matches(rule.Model, model) && Matches(rule.Frame, frame) && Matches(rule.Material, material))
            {
                value = value with
                {
                    Color = rule.Color,
                    Rate = rule.Rate
                };
            }
        }

        return value;

        static bool Matches(string selector, string value)
        {
            return selector.Length == 0 || selector == value;
        }
    }

    private byte[]? ReadOverride(string name)
    {
        string path = $"override/{name}";

        return ReadLooseAsset(path);
    }

    private int ReadTags(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        int decodedSize = 0;
        bool defaultStyle = true;
        while (stream.Length - stream.Position >= TagBytes)
        {
            // AAUnlimited writes DWORD tags in little-endian byte order.
            global::System.Text.Encoding receiverASCII = Encoding.ASCII;
            byte[] computedBytes = reader.ReadBytes(TagBytes)
                .Reverse()
                .ToArray();
            var tag = receiverASCII.GetString(computedBytes);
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
                    byte[] styleBytes = ReadBytes(reader, DefaultStyleBytes);
                    defaultStyle = Encoding.Unicode.GetString(styleBytes).TrimEnd('\0') == "(default)";
                    break;
                case "AUDS":
                    Skip(reader, StyleDataBytes);
                    break;
                case "Blob":
                    decodedSize = ReadBlobs(reader, decodedSize);
                    break;
                case "AOvT":
                    ReadModelRules(reader, defaultStyle);
                    break;
                case "HrHl":
                    ReadHairHighlight(reader, defaultStyle);
                    break;
                case "EtLN":
                    string leftEye = ReadText(reader);
                    ReferenceAsset(BlobKind.Eye, leftEye);
                    if (defaultStyle)
                    {
                        _leftEye = leftEye;
                    }
                    break;
                case "EtRN":
                    string rightEye = ReadText(reader);
                    ReferenceAsset(BlobKind.Eye, rightEye);
                    if (defaultStyle)
                    {
                        _rightEye = rightEye;
                    }
                    break;
                case "EhXN":
                    string eyeHighlight = ReadText(reader);
                    ReferenceAsset(BlobKind.Highlight, eyeHighlight);
                    if (defaultStyle)
                    {
                        _eyeHighlight = eyeHighlight;
                    }
                    break;
                case "TnRd":
                    string tan = ReadText(reader);
                    ReferenceTan(tan);
                    if (defaultStyle)
                    {
                        _tan = tan;
                    }
                    break;
                case "TanS":
                    Skip(reader, 1);
                    break;
                case "OlCl":
                    ReadOutlineColor(reader, defaultStyle);
                    break;
                case "TnCl":
                    uint tanColor = reader.ReadUInt32();
                    if (defaultStyle)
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
                    int wordBytes = ReadCount(reader) * sizeof(uint);
                    Skip(reader, wordBytes);
                    break;
                case "Slds":
                    int sliderBytes = ReadCount(reader) * VectorBytes;
                    Skip(reader, sliderBytes);
                    break;
                case "OvrT":
                case "OOvr":
                    ReadTextureRules(reader, defaultStyle);
                    break;
                case "ARdr":
                    ReadRedirects(reader, defaultStyle);
                    break;
                case "BnTr":
                    SkipBoneTransforms(reader);
                    break;
                case "BnT2":
                    SkipExtendedBoneTransforms(reader);
                    break;
                case "SMOL":
                    ReadOutlineRules(reader, defaultStyle);
                    break;
                case "SMSH":
                    SkipMeshShadows(reader);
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
        }

        return decodedSize;
    }

    private int ReadBlobs(BinaryReader reader, int decodedSize)
    {
        foreach (int _ in Rows(reader))
        {
            int type = reader.ReadInt32();
            string name = ReadText(reader);
            uint length = reader.ReadUInt32();
            if (length > MaximumDecodedBytes - decodedSize)
            {
                throw new InvalidDataException("Invalid card blob extent.");
            }

            BlobKind kind = (BlobKind)type;
            string path = AssetPath(kind, name);
            _assetReferences.Add(path);
            string normalizedName = name.Replace('\\', '/');
            string normalized = $"{kind}/{normalizedName}";
            var blob = new Blob(path, decodedSize, (int)length);
            _blobs.TryAdd(normalized, blob);

            decodedSize += (int)length;
        }

        return decodedSize;
    }

    private void ReadModelRules(BinaryReader reader, bool defaultStyle)
    {
        foreach (int _ in Rows(reader))
        {
            string archive = ReadText(reader);
            string member = ReadText(reader);
            string replacement = ReadText(reader);
            ReferenceAsset(BlobKind.Override, replacement);
            var rule = new Rule(archive, member, replacement);
            if (defaultStyle)
            {
                _rules.Add(rule);
            }
        }
    }

    private void ReadHairHighlight(BinaryReader reader, bool defaultStyle)
    {
        string highlight = ReadText(reader);
        if (highlight.Length > 0)
        {
            string path = "hair_highlights/" + highlight;
            ReferenceAsset(BlobKind.Override, path);
        }
        if (defaultStyle)
        {
            _hairHighlight = highlight;
        }
    }

    private void ReadOutlineColor(BinaryReader reader, bool defaultStyle)
    {
        uint outline = reader.ReadUInt32();
        if (defaultStyle)
        {
            global::System.Collections.Generic.List<global::CardModelOverrides.OutlineRule> receiverOutlines = _outlines;
            float computedR5 = (byte)outline / (float)byte.MaxValue;
            float computedG3 = (byte)(outline >> 8) / (float)byte.MaxValue;
            float computedB5 = (byte)(outline >> 16) / (float)byte.MaxValue;
            global::Godot.Color computedColor4 = new Color(computedR5,
                computedG3, computedB5);
            global::CardModelOverrides.OutlineRule computedItem = new(
                "",
                "",
                "",
                computedColor4,
                OutlineRateScale);
            receiverOutlines.Add(computedItem);
        }
    }

    private void ReadTextureRules(BinaryReader reader, bool defaultStyle)
    {
        foreach (int _ in Rows(reader))
        {
            string source = ReadText(reader);
            string target = ReadText(reader);
            ReferenceAsset(BlobKind.Override, target);
            if (defaultStyle)
            {
                _textures[source] = target;
            }
        }
    }

    private void ReadRedirects(BinaryReader reader, bool defaultStyle)
    {
        foreach (int _ in Rows(reader))
        {
            string sourceArchive = ReadText(reader);
            string sourceMember = ReadText(reader);
            string targetArchive = ReadText(reader);
            string targetMember = ReadText(reader);
            if (defaultStyle)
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

    private void SkipBoneTransforms(BinaryReader reader)
    {
        foreach (int _ in Rows(reader))
        {
            ReadText(reader);
            Skip(reader, MatrixBytes);
        }
    }

    private void SkipExtendedBoneTransforms(BinaryReader reader)
    {
        foreach (int _ in Rows(reader))
        {
            Skip(reader, sizeof(uint));
            ReadText(reader);
            ReadText(reader);
            Skip(reader, ExtendedBoneTransformBytes);
        }
    }

    private void ReadOutlineRules(BinaryReader reader, bool defaultStyle)
    {
        foreach (int _ in Rows(reader))
        {
            string model = ReadText(reader);
            string frame = ReadText(reader);
            string material = ReadText(reader);
            int words = ReadCount(reader);
            if (!defaultStyle || words < OutlineWordCount)
            {
                global::System.IO.BinaryReader computedReader = reader;
                int computedCount = words * sizeof(uint);
                Skip(computedReader, computedCount);
                continue;
            }
            float computedValue2 = reader.ReadUInt32() / (float)byte.MaxValue;
            float r = Mathf.Clamp(computedValue2, 0, 1);
            float computedValue3 = reader.ReadUInt32() / (float)byte.MaxValue;
            float g = Mathf.Clamp(computedValue3, 0, 1);
            float computedValue4 = reader.ReadUInt32() / (float)byte.MaxValue;
            float b = Mathf.Clamp(computedValue4, 0, 1);
            float rate = reader.ReadSingle();
            global::System.IO.BinaryReader computedReader2 = reader;
            int computedCount2 = (words - OutlineWordCount) * sizeof(uint);
            Skip(computedReader2, computedCount2);
            if (float.IsFinite(rate))
            {
                global::System.Collections.Generic.List<global::CardModelOverrides.OutlineRule> receiverOutlines2 = _outlines;
                string computedModel12 = model;
                string computedFrame3 = frame;
                string computedMaterial3 = material;
                global::Godot.Color computedColor5 = new Color(r, g, b);
                float computedRate = rate * OutlineRateScale;
                global::CardModelOverrides.OutlineRule computedItem2 = new(
                    computedModel12,
                    computedFrame3,
                    computedMaterial3,
                    computedColor5,
                    computedRate);
                receiverOutlines2.Add(computedItem2);
            }
        }
    }

    private void SkipMeshShadows(BinaryReader reader)
    {
        foreach (int _ in Rows(reader))
        {
            ReadText(reader);
            ReadText(reader);
            ReadText(reader);
            global::System.IO.BinaryReader computedReader3 = reader;
            int computedCount3 = ReadCount(reader) * sizeof(uint);
            Skip(computedReader3, computedCount3);
        }
    }

    private void SkipFiles(BinaryReader reader)
    {
        foreach (int _ in Rows(reader))
        {
            Skip(reader, sizeof(uint));
            ReadText(reader);
            global::System.IO.BinaryReader computedReader4 = reader;
            int computedCount4 = ReadCount(reader, MaximumDecodedBytes);
            _hasInlineAssets |= computedCount4 > 0;
            Skip(computedReader4, computedCount4);
        }
    }

    private static IEnumerable<int> Rows(BinaryReader reader)
    {
        int computedCount5 = ReadCount(reader);

        return Enumerable.Range(0, computedCount5);
    }

    private static int ReadCount(BinaryReader reader, int maximum = MaximumRows)
    {
        int count = reader.ReadInt32();

        return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid card appearance count.");
    }

    private static string ReadText(BinaryReader reader)
    {
        int count = ReadCount(reader, MaximumTextCharacters) * sizeof(char);
        byte[] bytes = ReadBytes(reader, count);

        return Encoding.Unicode.GetString(bytes).TrimEnd('\0');
    }

    private static byte[] ReadBytes(BinaryReader reader, int count)
    {
        byte[] bytes = reader.ReadBytes(count);

        return bytes.Length == count ? bytes : throw new EndOfStreamException();
    }

    private static void Skip(BinaryReader reader, int count)
    {
        if (count > reader.BaseStream.Length - reader.BaseStream.Position)
        {
            throw new EndOfStreamException();
        }

        reader.BaseStream.Position += count;
    }
}
