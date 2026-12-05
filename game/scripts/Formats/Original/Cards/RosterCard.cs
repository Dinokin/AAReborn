using System.Buffers.Binary;
using System.Text;
using Godot;
using AAReborn.Characters;
using AAReborn.Formats.AA2U;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    internal readonly record struct RosterName(byte Gender, string Family, string Given);

    private const int MaxPortraitBytes = 4 * 1024 * 1024;
    private const int V103HeaderSize = 0xbc7;
    private const uint NativeCardVersion = 103;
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
    internal const int MaximumPortraitDimension = 1024;
    internal const int MaximumClub = 7;
    private const int ShiftJisCodePage = 932;
    private const int PngSignatureBytes = 8;
    private const int PngChunkOverheadBytes = 12;
    private const int PngChunkTypeBytes = 4;
    private const int MinimumPngBytes = 33;
    private const int PngWidthOffset = 16;
    private const int PngHeightOffset = 20;
    private const int NativeNameBytes = 260;
    private const int MaximumNameRunes = 64;
    private const int FirstPrintableAscii = 0x20;
    private const int AsciiDelete = 0x7f;
    private const int BitsPerByte = 8;
    private const uint CrcPolynomial = 0xedb88320u;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private static readonly byte[] NativeMarker = Convert.FromHexString("817983478366834283628367817a0000");
    private static readonly byte[] PngHeader = Convert.FromHexString("89504e470d0a1a0a0000000d49484452");

    // 0x537E80 writes live field +6CA to v103 payload offset +6A1.
    internal static int ReadVoicePitchSelector(ReadOnlySpan<byte> payload)
    {
        return payload.Length > NativeVoicePitchOffset ? payload[NativeVoicePitchOffset] : NeutralVoicePitchSelector;
    }

    internal static int PreviewLength(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(PngHeader))
        {
            throw new InvalidDataException("Missing card preview PNG.");
        }

        int chunkOffset = PngSignatureBytes;
        while (bytes.Length - chunkOffset >= PngChunkOverheadBytes)
        {
            var sizeField = bytes[chunkOffset..];
            uint chunkPayloadBytes = BinaryPrimitives.ReadUInt32BigEndian(sizeField);
            if (chunkPayloadBytes > bytes.Length - chunkOffset - PngChunkOverheadBytes)
            {
                break;
            }

            int typeOffset = chunkOffset + sizeof(uint);
            bool isEndChunk = bytes.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("IEND"u8);
            chunkOffset += (int)chunkPayloadBytes + PngChunkOverheadBytes;
            if (isEndChunk && chunkPayloadBytes == 0)
            {
                return chunkOffset;
            }
        }
        throw new InvalidDataException("Truncated card preview PNG.");
    }


    internal static int ReadCampusBodyVariant(ReadOnlySpan<byte> card, bool female)
    {
        return ReadCampusBodyVariantField(NativeFields(card), female);
    }

    internal static int ReadCampusBodyVariantField(ReadOnlySpan<byte> fields, bool female)
    {
        return fields[female ? NativeHeightOffset : NativeMaleBodyVariantOffset];
    }

    internal static int ReadStoredCampusHeight(ReadOnlySpan<byte> card)
    {
        return card[PreviewLength(card) + NativeHeightOffset];
    }

    internal static int ReadCampusHeightCategory(byte[]? card)
    {
        return card is null ? DefaultCampusHeightCategory : ReadOptionalCampusHeight(card) ?? DefaultCampusHeightCategory;
    }

    internal static int? ReadOptionalCampusHeight(ReadOnlySpan<byte> card)
    {
        int heightFieldOffset = PreviewLength(card) + NativeHeightOffset;

        return (uint)heightFieldOffset < card.Length ? card[heightFieldOffset] : null;
    }

    internal static int ReadCampusChestSize(ReadOnlySpan<byte> card)
    {
        return NativeFields(card)[NativeChestSizeOffset];
    }

    internal static int ReadCampusFigureField(ReadOnlySpan<byte> fields)
    {
        return fields[NativeFigureOffset];
    }

    internal static int CardPersonality(byte[] card)
    {
        int header = PreviewLength(card);

        return ReadAppearance(card.AsMemory(0, header))?.ExtendedPersonalityId ?? card[header + NativePersonalityOffset];
    }

    internal static RosterName ReadRosterName(RosterMember member)
    {
        var native = NativeFields(member.NativeCard!);

        return new(native[NativeGenderOffset], ReadCreatorText(native.Slice(NativeFamilyNameOffset, NativeNameBytes)), ReadCreatorText(native.Slice(NativeGivenNameOffset, NativeNameBytes)));
    }

    internal readonly record struct NativeCardLayout(int PreviewBytes, int NativeBytes, byte Gender, SavedAppearance? Appearance);

    internal static NativeCardLayout ReadLayout(ReadOnlyMemory<byte> card)
    {
        var layout = ReadNativeLayout(card.Span);

        return layout with { Appearance = ReadAppearance(card[..layout.PreviewBytes]) };
    }

    private static NativeCardLayout ReadNativeLayout(ReadOnlySpan<byte> bytes)
    {
        int header = PreviewLength(bytes);
        var nativeFields = bytes[header..];
        bool invalidVersion = nativeFields.Length < V103HeaderSize + NativeLengthBytes || !nativeFields.StartsWith(NativeMarker);
        if (!invalidVersion)
        {
            var versionField = nativeFields[NativeVersionOffset..];
            invalidVersion = BinaryPrimitives.ReadUInt32LittleEndian(versionField) != NativeCardVersion;
        }
        if (invalidVersion)
        {
            throw new InvalidDataException("Expected a version 103 character card.");
        }

        var gender = nativeFields[NativeGenderOffset];
        if (gender > 1)
        {
            throw new InvalidDataException("Invalid character card gender.");
        }

        uint portraitLength = BinaryPrimitives.ReadUInt32LittleEndian(nativeFields[NativePortraitLengthOffset..]);
        if (portraitLength > nativeFields.Length - V103HeaderSize - NativeLengthBytes)
        {
            throw new InvalidDataException("Truncated character card portrait.");
        }

        int nativeSize = V103HeaderSize + (int)portraitLength + NativeLengthBytes;
        var nativeLengthField = nativeFields[(nativeSize - NativeLengthBytes)..];
        if (BinaryPrimitives.ReadUInt32LittleEndian(nativeLengthField) != nativeSize)
        {
            throw new InvalidDataException("Invalid character card length.");
        }

        return new(header, nativeSize, gender, null);
    }

    internal static RosterMember ReadNative(ReadOnlyMemory<byte> bytes, string filename)
    {
        return ProjectMember(bytes.Span, filename, ReadLayout(bytes));
    }

    internal static RosterMember ProjectMember(ReadOnlySpan<byte> bytes, string filename, NativeCardLayout layout)
    {
        var nativeFields = bytes[layout.PreviewBytes..];
        var familyField = nativeFields[NativeFamilyNameOffset..];
        var family = ReadName(familyField);
        var givenField = nativeFields[NativeGivenNameOffset..];
        var given = ReadName(givenField);
        if (family.Length == 0 && given.Length == 0)
        {
            if (filename.Length == 0)
            {
                family = "Unnamed";
            }
            else
            {
                string fallbackName = filename.GetBaseName()
                    .Replace('\n', ' ')
                    .Replace('\r', ' ');
                family = LimitFallbackName(fallbackName);
            }
        }

        var portrait = "";
        int consumedBytes = layout.PreviewBytes + layout.NativeBytes;
        int portraitLength = layout.NativeBytes - V103HeaderSize - NativeLengthBytes;
        if (portraitLength <= MaxPortraitBytes)
        {
            var png = nativeFields.Slice(V103HeaderSize, portraitLength);
            if (IsBoundedPng(png, MaximumPortraitDimension))
            {
                portrait = Convert.ToBase64String(png);
            }
        }

        int storedClub = (int)nativeFields[NativeClubOffset];
        int club = Math.Min(storedClub, MaximumClub);
        byte[]? imported = null;
        if (bytes.Length >= consumedBytes + CardFooterBytes && AssetFooterStart(bytes) >= 0)
        {
            imported = bytes.ToArray();
        }
        var member = new RosterMember(
            family,
            given,
            layout.Gender,
            club,
            portrait,
            filename)
        {
            NativeCard = bytes[..consumedBytes].ToArray(),
            ImportedCardData = imported,
            Appearance = layout.Appearance?.Settings,
            AuthorName = layout.Appearance?.AuthorName ?? "",
            AccessoriesByLook = layout.Appearance?.AccessoriesByLook,
            ExtendedHair = layout.Appearance?.ExtendedHair,
            Personality = layout.Appearance?.ExtendedPersonalityId ?? nativeFields[NativePersonalityOffset],
        };
        if (layout.Appearance?.LegacyFileRules is not { Count: > 0 } legacy)
            return member;

        var source = imported ?? member.NativeCard;
        var chunk = AauCardMetadata.MigrateFileRules(AauChunkMemory(source, layout.PreviewBytes), legacy);
        var migrated = WriteStandalone(member, source.AsSpan(0, layout.PreviewBytes), chunk, CompressedAssets(source, layout.PreviewBytes));
        int nativeLength = PreviewLength(migrated) + layout.NativeBytes;

        return member with { NativeCard = migrated[..nativeLength], ImportedCardData = migrated };
    }

    internal static void WriteNative(BinaryWriter writer, RosterMember member)
    {
        byte[] card = member.NativeCard ?? throw new InvalidDataException("A roster member has no native card.");
        int previewLength = PreviewLength(card);
        var preview = card.AsSpan(0, previewLength);
        var aauChunk = AauChunk(preview);
        if (member.ImportedCardData is { Length: > 0 } source)
        {
            var importedChunk = AauChunkFromCard(source);
            if (!importedChunk.IsEmpty)
                aauChunk = importedChunk;
        }

        WriteAppearancePreview(writer, member, preview, aauChunk);
        var native = card.AsSpan(previewLength);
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
        int length = 0;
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
        foreach (var encoded in encodedNameSpan[..NativeNameBytes])
        {
            var character = encoded ^ byte.MaxValue;
            if (character == 0)
            {
                break;
            }

            if (character < FirstPrintableAscii || character == AsciiDelete)
            {
                return "";
            }

            name[decodedByteCount++] = (byte)character;
        }

        var nameField = name[..decodedByteCount];
        string decodedName = ShiftJis.GetString(nameField).Trim();

        return LimitFallbackName(decodedName);
    }

    private static string LimitFallbackName(string name)
    {
        if (name.Length <= MaximumNameRunes)
            return name;

        var utf16Length = 0;
        foreach (var rune in name.EnumerateRunes().Take(MaximumNameRunes))
        {
            utf16Length += rune.Utf16SequenceLength;
        }

        return name[..utf16Length];
    }

    internal static bool IsBoundedPng(ReadOnlySpan<byte> bytes, int maxDimension)
    {
        if (bytes.Length < MinimumPngBytes || !bytes.StartsWith(PngHeader))
        {
            return false;
        }

        var dimensions = ReadPngDimensions(bytes);

        return dimensions.Width > 0 && dimensions.Width <= maxDimension && dimensions.Height > 0 && dimensions.Height <= maxDimension;
    }

    internal readonly record struct PngDimensions(uint Width, uint Height);

    internal static PngDimensions ReadPngDimensions(ReadOnlySpan<byte> bytes)
    {
        return new(BinaryPrimitives.ReadUInt32BigEndian(bytes[PngWidthOffset..]), BinaryPrimitives.ReadUInt32BigEndian(bytes[PngHeightOffset..]));
    }
}
