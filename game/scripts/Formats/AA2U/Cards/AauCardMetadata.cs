using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters.Appearance.Overrides;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed partial class AauCardMetadata
{
    internal const int TagBytes = sizeof(uint);
    private const int MinimumTagStart = 16;
    internal const int TagPrefixBytes = 8;
    internal const int SupportedVersion = 3;
    private const int LegacyModuleVersion = 2;
    private const int TextLengthBytes = sizeof(int);
    private int _metadataVersion;

    private int _parsedEnd;

    private bool SkipAppearance => ReadingModulesOnly || (_styleWalk is { } walk && walk.RequestedIndex != walk.Index);
    private bool SkipAssets => ReadingModulesOnly || _styleWalk is { RequestedIndex: EnumerateStyles };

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
        int tagStart = AauCardEnvelope.FindAauTags(card, previewLength);

        if (tagStart < MinimumTagStart)
            return null;

        int tagSizeOffset = tagStart - TagPrefixBytes;
        Span<byte> tagSizeField = card.AsSpan(tagSizeOffset, sizeof(uint));
        uint tagSize = BinaryPrimitives.ReadUInt32BigEndian(tagSizeField);

        if (tagSize > previewLength - tagStart - TagBytes)
            return null;

        try
        {
            AauCardEnvelope.AssetFooter? footer = AauCardEnvelope.ReadAssetFooter(card, previewLength);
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
                    _metadataVersion = reader.ReadInt32();

                    if (_metadataVersion is not (LegacyModuleVersion or SupportedVersion))
                        return 0;

                    break;
                case MetadataTag.AUSS:
                    // DEVIATION: original walks every style; the default view stops at the first alternate. Reason: rendering the default only needs its own appearance data.
                    if (_moduleReader is not null)
                        BinaryFormat.Skip(reader, StyleNameBytes);
                    else if (_styleWalk is { } styles)
                        styles.ReadName(ReadStyleName(reader), tagStart);
                    else if (ReadStyleName(reader) != DefaultStyleName)
                        return decodedSize;

                    break;
                case MetadataTag.AUDS:
                    if (_styleWalk is { RequestedIndex: EnumerateStyles } catalog)
                        catalog.ReadNativeData(ReadBytes(reader, AauCardStyle.PackedBytes), tagStart);
                    else
                        BinaryFormat.Skip(reader, AauCardStyle.PackedBytes);

                    break;
                case MetadataTag.Blob:
                    decodedSize = ReadBlobs(reader, decodedSize);

                    break;
                case MetadataTag.AOvT:
                    ReadArchiveReplacements(reader);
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
                    BinaryFormat.Skip(reader, 1);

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
                    BinaryFormat.Skip(reader, sizeof(uint));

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
                    BinaryFormat.Skip(reader, fileBytes);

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

    private void ReadMetadata(ReadOnlyMemory<byte> metadata)
    {
        using var reader = new BinaryReader(BinaryFormat.Open(metadata));
        ReadTags(reader);

        if (_metadataVersion is not (LegacyModuleVersion or SupportedVersion))
            throw new InvalidDataException("Could not read this card's AA2U appearance metadata.");
    }

    private static void WriteAauText(BinaryWriter writer, string text)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(text);
        writer.Write(text.Length);
        writer.Write(bytes);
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

    private readonly record struct TagRange(int Start, int End);

    private enum AssetLoadingMode
    {
        Skip,
        Validate,
        OnDemand
    }
}