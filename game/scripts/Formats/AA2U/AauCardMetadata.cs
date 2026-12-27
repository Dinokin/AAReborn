using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    internal const int TagBytes = sizeof(uint);
    internal const string DefaultStyleName = "(default)";
    private const int StyleNameBytes = 64;
    private const int MinimumTagStart = 16;
    internal const int TagPrefixBytes = 8;
    internal const int SupportedVersion = 3;
    private const int LegacyModuleVersion = 2;
    private const int TextLengthBytes = sizeof(int);
    private const int MinimumBlobBytes = sizeof(int) + TextLengthBytes + sizeof(uint);
    private const int MinimumModelRuleBytes = 3 * TextLengthBytes;
    private const int MinimumFileRuleBytes = 2 * TextLengthBytes;
    private const int MinimumRedirectBytes = 4 * TextLengthBytes;
    internal const float OutlineRateScale = 0.5f;
    private readonly Dictionary<string, Blob> _blobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AauFileOverride> _importedFileOverrides = [];
    private readonly Dictionary<string, List<string>> _objects = new(StringComparer.Ordinal);

    private readonly List<Rule> _rules = [];
    private readonly Dictionary<string, List<string>> _textures = new(StringComparer.Ordinal);
    private AauModuleCardData? _moduleData;
    private AauModuleReader? _moduleReader;
    private Lazy<byte[]>? _packedAssets;
    private int _parsedEnd;
    private StyleWalk? _styleWalk;

    private bool ReadingModulesOnly => _moduleReader is not null;
    private bool SkipAppearance => ReadingModulesOnly || (_styleWalk is { } walk && walk.RequestedIndex != walk.Index);
    private bool SkipAssets => ReadingModulesOnly || _styleWalk is { RequestedIndex: EnumerateStyles };

    internal IReadOnlyList<Rule> Rules => _rules;
    internal IReadOnlyList<AauFileOverride> ImportedFileOverrides => _importedFileOverrides;
    internal Color? OutlineColor { get; private set; }
    internal IReadOnlyDictionary<string, List<string>> Textures => _textures;
    internal IReadOnlyDictionary<string, List<string>> Objects => _objects;
    internal IReadOnlyDictionary<string, Blob> Blobs => _blobs;
    internal byte[] DecodedAssets => _packedAssets?.Value ?? [];
    internal string HairHighlight { get; private set; } = "";

    internal string LeftEye { get; private set; } = "";

    internal string RightEye { get; private set; } = "";

    internal string EyeHighlight { get; private set; } = "";

    internal IReadOnlyList<Redirect> Redirects => _redirects;
    internal string Tan { get; private set; } = "";

    internal bool HasTanColor { get; private set; }

    internal uint TanColor { get; private set; }

    internal IReadOnlyList<SubmeshOutlineRule> SubmeshOutlines => _submeshOutlines;
    internal IReadOnlyList<SubmeshShadowRule> SubmeshShadows => _submeshShadows;
    internal IReadOnlyDictionary<AauTransformSelector, List<AauSrt>> FrameTransformRules => _frameTransformRules;
    internal IReadOnlyDictionary<AauTransformSelector, List<AauSrt>> BoneTransformRules => _boneTransformRules;
    internal IReadOnlyCollection<string> AssetReferences => _assetReferences;
    internal bool HasInlineAssets { get; private set; }

    internal AauSliderValue[] SliderRecords { get; private set; } = [];

    internal static AauCardMetadata? Read(byte[] card, int previewLength, bool loadAssets = true) => ReadCard(card, previewLength, loadAssets ? AssetLoadingMode.Validate : AssetLoadingMode.Skip, null);

    internal static AauCardMetadata? ReadForModel(byte[] card, int previewLength, int? styleIndex)
    {
        AauCardMetadata? requested = styleIndex is { } index
            ? new AauCardMetadata
            {
                _styleWalk = new StyleWalk(index)
            }
            : null;

        return ReadCard(card, previewLength, AssetLoadingMode.OnDemand, requested);
    }

    private static AauCardMetadata? ReadCard(byte[] card, int previewLength, AssetLoadingMode mode, AauCardMetadata? requested)
    {
        int tagStart = RosterCard.FindAauTags(card, previewLength);

        if (tagStart < MinimumTagStart)
            return null;

        int tagSizeOffset = tagStart - TagPrefixBytes;
        Span<byte> tagSizeField = card.AsSpan(tagSizeOffset, sizeof(uint));
        uint tagSize = BinaryPrimitives.ReadUInt32BigEndian(tagSizeField);

        if (tagSize > previewLength - tagStart - TagBytes)
            return null;

        try
        {
            RosterCard.AssetFooter? footer = RosterCard.ReadAssetFooter(card, previewLength);
            AauCardMetadata overrides = requested ?? new AauCardMetadata();
            overrides._assetFooter = footer;

            var tagLength = (int)tagSize;
            using var stream = new MemoryStream(card, tagStart, tagLength, false);
            using var reader = new BinaryReader(stream);
            int decodedSize = overrides.ReadTags(reader);

            if (mode != AssetLoadingMode.Skip && footer is { CompressedLength: > 0 })
            {
                if (decodedSize == 0 || overrides._blobs.Count == 0)
                    throw new InvalidDataException("Character card blob metadata is missing.");

                overrides._packedAssets = PackedAssets(card.AsMemory(footer.BlobStart, footer.CompressedLength), decodedSize);

                if (mode == AssetLoadingMode.Validate && overrides.DecodedAssets.Length != decodedSize)
                    throw new InvalidDataException("Character card blob data is truncated.");
            }

            return overrides;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    private static Lazy<byte[]> PackedAssets(ReadOnlyMemory<byte> compressed, int decodedSize)
    {
        // Model lookups prefer installed files. Only unpack the card if a lookup falls through.
        return new Lazy<byte[]>(Decode);

        byte[] Decode()
        {
            byte[] decoded = GC.AllocateUninitializedArray<byte>(decodedSize);

            return NativeAnimation.DecodeZstd(compressed.Span, decoded) ? decoded : [];
        }
    }

    internal static AauModuleCardData? ReadModuleData(byte[] card)
    {
        try
        {
            ReadOnlyMemory<byte> chunk = RosterCard.AauChunkMemory(card, RosterCard.PreviewLength(card));

            if (chunk.IsEmpty)
                return null;

            AauCardMetadata parsed = ReadProgramMetadata(chunk[TagPrefixBytes..^TagBytes]);

            return parsed._assetVersion is LegacyModuleVersion or SupportedVersion ? parsed._moduleData : null;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    private int ReadTags(BinaryReader reader)
    {
        Stream stream = reader.BaseStream;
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
                case MetadataTag.EtLN:
                case MetadataTag.EtRN:
                case MetadataTag.EhXN:
                    ReadNamedTexture(reader, tag, tagStart);

                    break;
                case MetadataTag.TnRd:
                    string tan = ReadAppearanceText(reader);

                    if (!SkipAppearance)
                    {
                        if (_tanEdits.Name is not null)
                            _tanBlocks!.Add(new TagRange(tagStart, (int)stream.Position));

                        Tan = tan;
                        ReferenceTan(Tan);
                    }

                    break;
                case MetadataTag.TanS:
                    Skip(reader, 1);

                    break;
                case MetadataTag.OlCl:
                    ReadOutlineColor(reader);

                    break;
                case MetadataTag.TnCl:
                    uint tanColor = reader.ReadUInt32();

                    if (!SkipAppearance)
                    {
                        if (_tanEdits.Color.HasValue)
                            _tanBlocks!.Add(new TagRange(tagStart, (int)stream.Position));

                        // AA2U passes TnCl directly to the renderer as an opaque ARGB color.
                        TanColor = 0xff000000 | tanColor;
                        HasTanColor = true;
                    }

                    break;
                case MetadataTag.HrRd:
                    Skip(reader, sizeof(uint));

                    break;
                case MetadataTag.HrA0:
                case MetadataTag.HrA1:
                case MetadataTag.HrA2:
                case MetadataTag.HrA3:
                    ReadExtraHair(reader, (int)(tag - MetadataTag.HrA0), tagStart);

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
                    int fileBytes = ReadCount(reader, sizeof(byte));
                    HasInlineAssets |= !SkipAppearance && fileBytes > 0;
                    Skip(reader, fileBytes);

                    break;
                case MetadataTag.File:
                    SkipFiles(reader);

                    break;
                case MetadataTag.TrGv when _moduleReader is not null:
                    IReadOnlyList<AauGlobal> globals = _moduleReader.ReadGlobals();

                    if (!_moduleReader.DiscardPrograms)
                        _moduleData = (_moduleData ?? AauModuleCardData.Empty) with
                        {
                            Globals = globals
                        };

                    TrackProgramTag(tagStart, stream);

                    break;
                case MetadataTag.Trgs when _moduleReader is not null:
                    _moduleReader.SkipStandaloneTriggers();

                    break;
                case MetadataTag.TrMd when _moduleReader is not null:
                    IReadOnlyList<AauModule> modules = _moduleReader.ReadModules();

                    if (!_moduleReader.DiscardPrograms)
                        _moduleData = (_moduleData ?? AauModuleCardData.Empty) with
                        {
                            Modules = modules
                        };

                    TrackProgramTag(tagStart, stream);

                    break;
                case MetadataTag.TrAt when _moduleReader is not null:
                    IReadOnlyDictionary<string, AauValue> cardStorage = _moduleReader.ReadCardStorage();

                    if (!_moduleReader.DiscardPrograms)
                        _moduleData = (_moduleData ?? AauModuleCardData.Empty) with
                        {
                            CardStorage = cardStorage
                        };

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
        for (int remaining = ReadCount(reader, MinimumBlobBytes); remaining > 0; remaining--)
        {
            int storedBlobKind = reader.ReadInt32();
            string name = ReadText(reader, SkipAssets);
            uint blobByteCount = reader.ReadUInt32();

            if (SkipAssets)
                continue;

            if (blobByteCount > Array.MaxLength - decodedSize)
                throw new InvalidDataException("Invalid card blob extent.");

            var kind = (BlobKind)storedBlobKind;
            string path = AssetPath(kind, name);
            _assetReferences.Add(path);
            _blobs.TryAdd(path, new Blob(path, decodedSize, (int)blobByteCount));

            decodedSize += (int)blobByteCount;
        }

        return decodedSize;
    }

    private void ReadModelRules(BinaryReader reader)
    {
        for (int remaining = ReadCount(reader, MinimumModelRuleBytes); remaining > 0; remaining--)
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

    private void ReadOutlineColor(BinaryReader reader)
    {
        uint outline = reader.ReadUInt32();

        if (SkipAppearance)
            return;

        float outlineRed = (byte)outline / (float)byte.MaxValue;
        float outlineGreen = (byte)(outline >> 8) / (float)byte.MaxValue;
        float outlineBlue = (byte)(outline >> 16) / (float)byte.MaxValue;
        OutlineColor = new Color(outlineRed, outlineGreen, outlineBlue);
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

    private void SkipFiles(BinaryReader reader)
    {
        for (int remaining = ReadCount(reader, MinimumBlobBytes); remaining > 0; remaining--)
        {
            Skip(reader, sizeof(uint));
            ReadText(reader, true);
            int inlineFileByteCount = ReadCount(reader, sizeof(byte));
            HasInlineAssets |= !SkipAssets && inlineFileByteCount > 0;
            Skip(reader, inlineFileByteCount);
        }
    }

    private static int ReadCount(BinaryReader reader, int minimumBytes)
    {
        int count = reader.ReadInt32();
        Stream stream = reader.BaseStream;
        long remaining = stream.Length - stream.Position;

        return count >= 0 && count <= remaining / minimumBytes ? count : throw new InvalidDataException("Invalid card appearance count.");
    }

    private string ReadAppearanceText(BinaryReader reader) => ReadText(reader, SkipAppearance);

    private static string ReadText(BinaryReader reader, bool skip)
    {
        int byteCount = ReadCount(reader, sizeof(char)) * sizeof(char);

        if (skip)
        {
            reader.BaseStream.Position += byteCount;

            return "";
        }

        return Encoding.Unicode.GetString(ReadBytes(reader, byteCount)).TrimEnd('\0');
    }

    private static byte[] ReadBytes(BinaryReader reader, int byteCount)
    {
        byte[] bytes = reader.ReadBytes(byteCount);

        return bytes.Length == byteCount ? bytes : throw new EndOfStreamException();
    }

    private static void Skip(BinaryReader reader, int byteCount)
    {
        if (byteCount > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new EndOfStreamException();

        reader.BaseStream.Position += byteCount;
    }

    internal static void ValidateCardAssets(CharacterEmbeddedAsset[] assets)
    {
        foreach (CharacterEmbeddedAsset asset in assets)
            ValidateCardAsset(asset);
    }

    internal static string ValidateCardAsset(CharacterEmbeddedAsset asset)
    {
        if (asset?.Bytes is null || string.IsNullOrEmpty(asset.Path))
            throw new InvalidDataException("Invalid embedded character asset.");

        return NormalizeAssetPath(asset.Path);
    }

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

    private enum AssetLoadingMode
    {
        Skip,
        Validate,
        OnDemand
    }
}