using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters;
using Godot;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    internal const int V103HeaderSize = 0xbc7;
    private const int NativeVersionOffset = 0x10;
    private const int NativeGenderOffset = 0x14;
    private const int NativeFamilyNameOffset = 0x15;
    private const int NativeGivenNameOffset = 0x119;
    private const int NativeDescriptionOffset = 0x21d;
    internal const int NativePersonalityOffset = 0x41d;
    internal const int NativeClubOffset = 0x428;
    private const int NativeMaleBodyVariantOffset = 0x429;
    internal const int NativeHeightOffset = 0x42a;
    private const int NativeStrengthGradeOffset = 0x691;
    private const int DefaultCampusHeightCategory = 1;
    internal const int NativeFigureOffset = 0x42b;
    internal const int NativeChestSizeOffset = 0x42f;
    internal const int NativeVoicePitchOffset = 0x6a1;
    private const int NeutralVoicePitchSelector = 2;
    internal const int NativePortraitLengthOffset = 0xbc3;
    private const int NativeLengthBytes = sizeof(uint);
    internal const int MaximumClub = 7;
    private const int ShiftJisCodePage = 932;
    private const int PngSignatureBytes = 8;
    private const int PngChunkOverheadBytes = 12;
    private const int PngChunkTypeBytes = 4;
    private const int MinimumPngBytes = 33;
    private const int PngWidthOffset = 16;
    private const int PngHeightOffset = 20;
    internal const int NativeNameBytes = 260;
    internal const int MaximumWrittenNameBytes = NativeNameBytes - 1;
    private const int FirstPrintableAscii = 0x20;
    private const int AsciiDelete = 0x7f;
    private const int BitsPerByte = 8;
    private const uint CrcPolynomial = 0xedb88320u;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private static readonly byte[] NativeMarker = Convert.FromHexString("817983478366834283628367817a0000");
    private static readonly byte[] PngHeader = Convert.FromHexString("89504e470d0a1a0a0000000d49484452");

    // 0x537E80 writes live field +6CA to v103 payload offset +6A1.
    internal static int ReadVoicePitchSelector(ReadOnlySpan<byte> payload) => payload.Length > NativeVoicePitchOffset ? payload[NativeVoicePitchOffset] : NeutralVoicePitchSelector;

    internal static int PreviewLength(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(PngHeader))
            throw new InvalidDataException("Missing card preview PNG.");

        int chunkOffset = PngSignatureBytes;

        while (bytes.Length - chunkOffset >= PngChunkOverheadBytes)
        {
            ReadOnlySpan<byte> sizeField = bytes[chunkOffset..];
            uint chunkPayloadBytes = BinaryPrimitives.ReadUInt32BigEndian(sizeField);

            if (chunkPayloadBytes > bytes.Length - chunkOffset - PngChunkOverheadBytes)
                break;

            int typeOffset = chunkOffset + sizeof(uint);
            bool isEndChunk = bytes.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("IEND"u8);
            chunkOffset += (int)chunkPayloadBytes + PngChunkOverheadBytes;

            if (isEndChunk && chunkPayloadBytes == 0)
                return chunkOffset;
        }

        throw new InvalidDataException("Truncated card preview PNG.");
    }


    internal static int ReadCampusBodyVariant(ReadOnlySpan<byte> card, bool female) => ReadCampusBodyVariantField(NativeFields(card), female);

    internal static int ReadCampusBodyVariantField(ReadOnlySpan<byte> fields, bool female) => fields[female ? NativeHeightOffset : NativeMaleBodyVariantOffset];

    internal static int ReadStoredCampusHeight(ReadOnlySpan<byte> card) => card[PreviewLength(card) + NativeHeightOffset];

    internal static int ReadCampusHeightCategory(byte[]? card) => card is null ? DefaultCampusHeightCategory : ReadOptionalCampusHeight(card) ?? DefaultCampusHeightCategory;

    internal static int? ReadOptionalCampusHeight(ReadOnlySpan<byte> card)
    {
        int heightFieldOffset = PreviewLength(card) + NativeHeightOffset;

        return (uint)heightFieldOffset < card.Length ? card[heightFieldOffset] : null;
    }

    internal static int ReadCampusChestSize(ReadOnlySpan<byte> card) => NativeFields(card)[NativeChestSizeOffset];

    internal static int ReadCampusFigureField(ReadOnlySpan<byte> fields) => fields[NativeFigureOffset];

    internal static int CardPersonality(byte[] card)
    {
        int header = PreviewLength(card);

        return card[header + NativePersonalityOffset];
    }

    internal static RosterName ReadRosterName(RosterMember member) => ReadRosterName(NativeFields(member.NativeCard!));

    private static RosterName ReadRosterName(ReadOnlySpan<byte> native) => new(native[NativeGenderOffset], ReadCreatorText(native.Slice(NativeFamilyNameOffset, NativeNameBytes)), ReadCreatorText(native.Slice(NativeGivenNameOffset, NativeNameBytes)));

    internal static NativeCardLayout ReadLayout(ReadOnlyMemory<byte> card)
    {
        ReadOnlySpan<byte> bytes = card.Span;
        int header = PreviewLength(bytes);
        ReadOnlySpan<byte> nativeFields = bytes[header..];

        if (nativeFields.Length <= NativeGenderOffset || !nativeFields.StartsWith(NativeMarker))
            throw new InvalidDataException("Missing native character card header.");

        var version = (NativeVersion)BinaryPrimitives.ReadUInt32LittleEndian(nativeFields[NativeVersionOffset..]);
        int wardrobeOffset = version == NativeVersion.V103 ? WardrobeFile.Offset : LegacyWardrobeOffset;
        int portraitOffset = wardrobeOffset + WardrobeFile.SlotCount * WardrobeRecordBytes(version);
        int headerSize = portraitOffset + sizeof(uint);

        if (nativeFields.Length < headerSize + NativeLengthBytes)
            throw new InvalidDataException("Truncated character card.");

        byte gender = nativeFields[NativeGenderOffset];

        if (gender > 1)
            throw new InvalidDataException("Invalid character card gender.");

        uint portraitLength = BinaryPrimitives.ReadUInt32LittleEndian(nativeFields[portraitOffset..]);

        if (portraitLength > nativeFields.Length - headerSize - NativeLengthBytes)
            throw new InvalidDataException("Truncated character card portrait.");

        int nativeSize = headerSize + (int)portraitLength + NativeLengthBytes;
        ReadOnlySpan<byte> nativeLengthField = nativeFields[(nativeSize - NativeLengthBytes)..];

        if (BinaryPrimitives.ReadUInt32LittleEndian(nativeLengthField) != nativeSize && ReadAssetFooter(bytes, header) is { } footer && footer.BlobStart != header + nativeSize)
            throw new InvalidDataException("Character card length conflicts with the AA2U asset boundary.");

        return new NativeCardLayout(header, nativeSize, gender, version);
    }

    internal static CatalogEntry ReadCatalogEntry(byte[] bytes, string filename, bool rosterOnly)
    {
        NativeCardLayout layout = ReadLayout(bytes);
        ReadOnlySpan<byte> fields = bytes.AsSpan(layout.PreviewBytes, layout.NativeBytes);

        if (rosterOnly)
            return new CatalogEntry(ReadRosterName(fields), fields[NativePersonalityOffset], []);

        int wardrobeOffset = layout.Version == NativeVersion.V103 ? WardrobeFile.Offset : LegacyWardrobeOffset;
        int portraitStart = wardrobeOffset + WardrobeFile.SlotCount * WardrobeRecordBytes(layout.Version) + sizeof(uint);
        ReadOnlySpan<byte> png = fields[portraitStart..^NativeLengthBytes];

        return new CatalogEntry(MemberName(fields, filename), fields[NativePersonalityOffset], IsBoundedPng(png, int.MaxValue) ? png.ToArray() : []);
    }

    private static RosterName MemberName(ReadOnlySpan<byte> nativeFields, string filename)
    {
        ReadOnlySpan<byte> familyField = nativeFields[NativeFamilyNameOffset..];
        string family = ReadName(familyField);
        ReadOnlySpan<byte> givenField = nativeFields[NativeGivenNameOffset..];
        string given = ReadName(givenField);

        if (family.Length == 0 && given.Length == 0)
        {
            if (filename.Length == 0)
            {
                family = "Unnamed";
            }
            else
            {
                string fallbackName = filename.GetBaseName().Replace('\n', ' ').Replace('\r', ' ');
                family = LimitFallbackName(fallbackName);
            }
        }

        return new RosterName(nativeFields[NativeGenderOffset], family, given);
    }

    internal static RosterMember ReadNative(ReadOnlyMemory<byte> bytes, string filename) => ProjectMember(bytes.Span, filename, ReadLayout(bytes));

    internal static RosterMember ProjectMember(ReadOnlySpan<byte> bytes, string filename, NativeCardLayout layout, bool preserveTail = false)
    {
        int consumedBytes = layout.PreviewBytes + layout.NativeBytes;
        bool imported = bytes.Length > consumedBytes && (preserveTail || AssetFooterStart(bytes) >= consumedBytes);

        return ProjectNativeMember(imported ? bytes : bytes[..consumedBytes], filename, layout, null);
    }

    internal static RosterMember ProjectPreview(byte[] card, string filename)
    {
        NativeCardLayout layout = ReadLayout(card);
        int consumedBytes = layout.PreviewBytes + layout.NativeBytes;

        // The browser owns this buffer. Keep large packed assets in place while the model is visible.
        return ProjectNativeMember(AssetFooterStart(card) >= consumedBytes ? card : card.AsSpan(0, consumedBytes), filename, layout, card);
    }

    private static RosterMember ProjectNativeMember(ReadOnlySpan<byte> bytes, string filename, NativeCardLayout layout, byte[]? ownedCard)
    {
        ReadOnlySpan<byte> source = bytes[..(layout.PreviewBytes + layout.NativeBytes)];
        byte[] native = layout.Version == NativeVersion.V103 ? source.ToArray() : UpgradeNative(source, layout);
        ReadOnlySpan<byte> nativeFields = native.AsSpan(layout.PreviewBytes);
        RosterName name = MemberName(nativeFields, filename);
        ReadOnlySpan<byte> png = nativeFields[V103HeaderSize..^NativeLengthBytes];
        byte[] portrait = IsBoundedPng(png, int.MaxValue) ? png.ToArray() : [];

        var storedClub = (int)nativeFields[NativeClubOffset];
        int club = Math.Min(storedClub, MaximumClub);

        byte[]? imported = null;

        if (bytes.Length > source.Length)
            imported = layout.Version == NativeVersion.V103 ? ownedCard ?? bytes.ToArray() : UpgradeImportedCard(bytes, source.Length, native);

        // DEVIATION: AA2 skips the trailing length. Rebuild it on our copies so backwards readers can locate the native header.
        if (layout.Version == NativeVersion.V103)
        {
            int lengthOffset = source.Length - NativeLengthBytes;
            BinaryPrimitives.WriteInt32LittleEndian(native.AsSpan(lengthOffset), layout.NativeBytes);

            if (imported is not null)
                BinaryPrimitives.WriteInt32LittleEndian(imported.AsSpan(lengthOffset), layout.NativeBytes);
        }

        return new RosterMember(name.Family, name.Given, layout.Gender, club, "", filename)
        {
            PortraitImage = new CardPortrait("", portrait),
            NativeCard = native,
            ImportedCardData = imported,
            Personality = nativeFields[NativePersonalityOffset]
        };
    }

    internal static void WriteNative(BinaryWriter writer, RosterMember member)
    {
        byte[] card = member.NativeCard ?? throw new InvalidDataException("A roster member has no native card.");
        int previewLength = PreviewLength(card);
        Span<byte> preview = card.AsSpan(0, previewLength);
        ReadOnlySpan<byte> aauChunk = AauChunk(preview);

        if (member.ImportedCardData is { Length: > 0 } source)
        {
            ReadOnlySpan<byte> importedChunk = AauChunkFromCard(source);

            if (!importedChunk.IsEmpty)
                aauChunk = importedChunk;
        }

        WriteCardPreview(writer, preview, aauChunk);
        Span<byte> native = card.AsSpan(previewLength);
        writer.Write(native[..NativeClubOffset]);
        byte storedClub = native[NativeClubOffset];
        writer.Write(Math.Min((int)storedClub, MaximumClub) == member.Club ? storedClub : (byte)member.Club);
        int afterClub = NativeClubOffset + sizeof(byte);

        if (member.Wardrobe is { } wardrobe)
        {
            writer.Write(native[afterClub..WardrobeFile.Offset]);
            Span<byte> records = stackalloc byte[WardrobeFile.Size];
            WardrobeFile.Encode(wardrobe, records);
            writer.Write(records);
            afterClub = WardrobeFile.Offset + WardrobeFile.Size;
        }

        writer.Write(native[afterClub..]);
    }

    internal static string ReadStorageName(ReadOnlySpan<byte> field)
    {
        Span<byte> name = stackalloc byte[NativeNameBytes];
        var length = 0;

        foreach (byte encoded in field[..NativeNameBytes])
        {
            if (encoded == byte.MaxValue)
                break;

            name[length++] = (byte)(encoded ^ byte.MaxValue);
        }

        return Encoding.Latin1.GetString(name[..length]);
    }

    private static string ReadName(ReadOnlySpan<byte> encodedNameSpan)
    {
        Span<byte> name = stackalloc byte[NativeNameBytes];
        var decodedByteCount = 0;

        foreach (byte encoded in encodedNameSpan[..NativeNameBytes])
        {
            int character = encoded ^ byte.MaxValue;

            if (character == 0)
                break;

            if (character < FirstPrintableAscii || character == AsciiDelete)
                return "";

            name[decodedByteCount++] = (byte)character;
        }

        Span<byte> nameField = name[..decodedByteCount];

        return ShiftJis.GetString(nameField).Trim();
    }

    internal static void ValidateNameLength(string name)
    {
        if (ShiftJis.GetByteCount(name) > MaximumWrittenNameBytes)
            throw new InvalidDataException($"Each name must fit in {MaximumWrittenNameBytes} Shift-JIS bytes.");
    }

    private static string LimitFallbackName(string name)
    {
        if (name.Length <= NativeNameBytes)
            return name;

        var utf16Length = 0;

        foreach (Rune rune in name.EnumerateRunes().Take(NativeNameBytes))
            utf16Length += rune.Utf16SequenceLength;

        return name[..utf16Length];
    }

    internal static bool IsBoundedPng(ReadOnlySpan<byte> bytes, int maxDimension)
    {
        if (bytes.Length < MinimumPngBytes || !bytes.StartsWith(PngHeader))
            return false;

        PngDimensions dimensions = ReadPngDimensions(bytes);

        return dimensions.Width > 0 && dimensions.Width <= maxDimension && dimensions.Height > 0 && dimensions.Height <= maxDimension;
    }

    internal static PngDimensions ReadPngDimensions(ReadOnlySpan<byte> bytes) => new(BinaryPrimitives.ReadUInt32BigEndian(bytes[PngWidthOffset..]), BinaryPrimitives.ReadUInt32BigEndian(bytes[PngHeightOffset..]));

    internal readonly record struct CatalogEntry(RosterName Name, int Personality, byte[] Portrait);
    internal readonly record struct RosterName(byte Gender, string Family, string Given);

    internal readonly record struct NativeCardLayout(int PreviewBytes, int NativeBytes, byte Gender, NativeVersion Version);

    internal readonly record struct PngDimensions(uint Width, uint Height);
}