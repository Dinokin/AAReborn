using System.Buffers.Binary;
using AAReborn.Characters;
using AAReborn.Formats.AA2U.Cards;
using AAReborn.Formats.Images;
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
    internal const int NativeClubOffset = 0x428;
    private const int NeutralVoicePitchSelector = 2;
    internal const int NativePortraitLengthOffset = 0xbc3;
    private const int NativeLengthBytes = sizeof(uint);
    internal const int MaximumClub = 7;
    private static readonly byte[] NativeMarker = Convert.FromHexString("817983478366834283628367817a0000");

    internal static ReadOnlySpan<byte> NativeFields(ReadOnlySpan<byte> card) => card[PreviewLength(card)..];

    internal static byte CardGender(ReadOnlySpan<byte> card) => NativeFields(card)[NativeGenderOffset];

    // 0x537E80 writes live field +6CA to v103 payload offset +6A1.
    internal static int ReadVoicePitchSelector(ReadOnlySpan<byte> payload) => payload.Length > OriginalCardFields.VoicePitch ? payload[OriginalCardFields.VoicePitch] : NeutralVoicePitchSelector;

    internal static int CardPersonality(byte[] card)
    {
        int header = PreviewLength(card);

        return card[header + OriginalCardFields.PersonalityField];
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
        int wardrobeOffset = version == NativeVersion.V103 ? WardrobeFormat.Offset : LegacyWardrobeOffset;
        int portraitOffset = wardrobeOffset + WardrobeFormat.SlotCount * WardrobeRecordBytes(version);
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

        if (BinaryPrimitives.ReadUInt32LittleEndian(nativeLengthField) != nativeSize && AauCardEnvelope.ReadAssetFooter(bytes, header) is { } footer && footer.BlobStart != header + nativeSize)
            throw new InvalidDataException("Character card length conflicts with the AA2U asset boundary.");

        return new NativeCardLayout(header, nativeSize, gender, version);
    }

    internal static CatalogEntry ReadCatalogEntry(byte[] bytes, string filename, bool rosterOnly)
    {
        NativeCardLayout layout = ReadLayout(bytes);
        ReadOnlySpan<byte> fields = bytes.AsSpan(layout.PreviewBytes, layout.NativeBytes);

        if (rosterOnly)
            return new CatalogEntry(ReadRosterName(fields), fields[OriginalCardFields.PersonalityField], []);

        int wardrobeOffset = layout.Version == NativeVersion.V103 ? WardrobeFormat.Offset : LegacyWardrobeOffset;
        int portraitStart = wardrobeOffset + WardrobeFormat.SlotCount * WardrobeRecordBytes(layout.Version) + sizeof(uint);
        ReadOnlySpan<byte> png = fields[portraitStart..^NativeLengthBytes];

        return new CatalogEntry(MemberName(fields, filename), fields[OriginalCardFields.PersonalityField], PngFormat.IsBoundedPng(png, int.MaxValue) ? png.ToArray() : []);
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
        bool imported = bytes.Length > consumedBytes && (preserveTail || AauCardEnvelope.AssetFooterStart(bytes) >= consumedBytes);

        return ProjectNativeMember(imported ? bytes : bytes[..consumedBytes], filename, layout, null);
    }

    internal static RosterMember ProjectPreview(byte[] card, string filename)
    {
        NativeCardLayout layout = ReadLayout(card);
        int consumedBytes = layout.PreviewBytes + layout.NativeBytes;

        // The browser owns this buffer. Keep large packed assets in place while the model is visible.
        return ProjectNativeMember(AauCardEnvelope.AssetFooterStart(card) >= consumedBytes ? card : card.AsSpan(0, consumedBytes), filename, layout, card);
    }

    private static RosterMember ProjectNativeMember(ReadOnlySpan<byte> bytes, string filename, NativeCardLayout layout, byte[]? ownedCard)
    {
        ReadOnlySpan<byte> source = bytes[..(layout.PreviewBytes + layout.NativeBytes)];
        byte[] native = layout.Version == NativeVersion.V103 ? source.ToArray() : UpgradeNative(source, layout);
        ReadOnlySpan<byte> nativeFields = native.AsSpan(layout.PreviewBytes);
        RosterName name = MemberName(nativeFields, filename);
        ReadOnlySpan<byte> png = nativeFields[V103HeaderSize..^NativeLengthBytes];
        byte[] portrait = PngFormat.IsBoundedPng(png, int.MaxValue) ? png.ToArray() : [];

        var storedClub = (int)nativeFields[NativeClubOffset];
        int club = Math.Min(storedClub, MaximumClub);

        byte[]? imported = null;

        if (bytes.Length > source.Length)
            imported = layout.Version == NativeVersion.V103 ? ownedCard ?? bytes.ToArray() : AauCardEnvelope.UpgradeImportedCard(bytes, source.Length, native);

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
            Personality = nativeFields[OriginalCardFields.PersonalityField]
        };
    }

    internal static void WriteNative(BinaryWriter writer, RosterMember member)
    {
        byte[] card = member.NativeCard ?? throw new InvalidDataException("A roster member has no native card.");
        int previewLength = PreviewLength(card);
        Span<byte> preview = card.AsSpan(0, previewLength);
        ReadOnlySpan<byte> aauChunk = AauCardEnvelope.AauChunk(preview);

        if (member.ImportedCardData is { Length: > 0 } source)
        {
            ReadOnlySpan<byte> importedChunk = AauCardEnvelope.AauChunkFromCard(source);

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
            writer.Write(native[afterClub..WardrobeFormat.Offset]);
            Span<byte> records = stackalloc byte[WardrobeFormat.Size];
            WardrobeFormat.Encode(wardrobe, records);
            writer.Write(records);
            afterClub = WardrobeFormat.Offset + WardrobeFormat.Size;
        }

        writer.Write(native[afterClub..]);
    }

    internal static byte[] WriteStandalone(ReadOnlySpan<byte> preview, ReadOnlySpan<byte> native, ReadOnlySpan<byte> aauChunk, ReadOnlySpan<byte> compressedAssets)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        WriteCardPreview(writer, preview, aauChunk);
        var nativeStart = (int)stream.Length;
        writer.Write(native);

        if (!aauChunk.IsEmpty)
            AauCardEnvelope.WriteAssets(writer, nativeStart, aauChunk.Length, compressedAssets);

        return stream.ToArray();
    }

    internal readonly record struct CatalogEntry(RosterName Name, int Personality, byte[] Portrait);
    internal readonly record struct RosterName(byte Gender, string Family, string Given);

    internal readonly record struct NativeCardLayout(int PreviewBytes, int NativeBytes, byte Gender, NativeVersion Version);
}