using System.Buffers.Binary;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Images;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int CreatorDescriptionBytes = 512;
    private const int CreatorChestFieldCount = 9;
    private const int DefaultCreatorSlider = 50;
    private const int DefaultCreatorTanOpacity = 10;

    internal static CreatorCardSnapshot ReadCreator(byte[] card, string filename, IReadOnlyList<CreatorCardField> fields)
    {
        NativeCardLayout layout = ReadLayout(card);
        RosterMember member = ProjectMember(card, filename, layout, true);
        int previewLength = layout.PreviewBytes;
        Span<byte> payload = member.NativeCard.AsSpan(previewLength);
        var values = new Dictionary<string, uint>(StringComparer.Ordinal);

        foreach (CreatorCardField field in fields)
            values[field.Key] = ReadCreatorField(payload, field);

        using var cover = new MemoryStream();
        using var writer = new BinaryWriter(cover);
        WritePreviewArtwork(writer, card.AsSpan(0, previewLength));
        writer.Write(card.AsSpan(previewLength - PngFormat.ChunkOverheadBytes, PngFormat.ChunkOverheadBytes));

        return new CreatorCardSnapshot
        {
            Member = member with
            {
                Wardrobe = WardrobeFormat.Decode(payload.Slice(WardrobeFormat.Offset, WardrobeFormat.Size))
            },
            Description = ReadCreatorText(payload.Slice(NativeDescriptionOffset, CreatorDescriptionBytes)),
            Cover = cover.ToArray(),
            Portrait = (member.PortraitImage.Png?.Length ?? member.PortraitImage.Encoded.Length) == 0 ? [] : payload[V103HeaderSize..^NativeLengthBytes].ToArray(),
            Values = values,
            NativeEyes = ReadEyeTexturePaths(payload)
        };
    }

    internal static RosterMember WriteCreator(CreatorCardSnapshot snapshot, IReadOnlyList<CreatorCardField> fields, byte[] importedCard)
    {
        RosterMember member = snapshot.Member;

        if (member.Gender is not (0 or 1) || member.Wardrobe!.Length != WardrobeFormat.SlotCount)
            throw new InvalidDataException("Invalid character data.");

        byte[] payload;
        byte? sourceGender = null;

        if (importedCard.Length > 0)
        {
            NativeCardLayout layout = ReadLayout(importedCard);
            sourceGender = layout.Gender;
            payload = importedCard.AsSpan(layout.PreviewBytes, NativePortraitLengthOffset).ToArray();
        }
        else
        {
            payload = DefaultCreatorPayload();
        }

        payload[NativeGenderOffset] = (byte)member.Gender;
        payload[OriginalCardFields.PersonalityField] = checked((byte)member.Personality);

        foreach (CreatorCardField field in fields)
        {
            if (field.Offset == OriginalCardFields.PersonalityField)
                continue;

            WriteCreatorField(payload, field, snapshot.Values[field.Key]);
        }

        WriteCreatorText(payload.AsSpan(NativeFamilyNameOffset, NativeNameBytes), member.Family);
        WriteCreatorText(payload.AsSpan(NativeGivenNameOffset, NativeNameBytes), member.Given);
        WriteCreatorText(payload.AsSpan(NativeDescriptionOffset, CreatorDescriptionBytes), snapshot.Description);

        foreach (KeyValuePair<CreatorItem, string> item in snapshot.ItemEdits)
            WriteCreatorText(payload.AsSpan(CreatorItemOffset(item.Key), NativeNameBytes), item.Value);

        WriteEyeTexturePaths(payload, snapshot.EyeEdits);
        WardrobeFormat.Encode(member.Wardrobe, payload.AsSpan(WardrobeFormat.Offset, WardrobeFormat.Size));

        return member with
        {
            Club = payload[NativeClubOffset],
            PortraitImage = new CardPortrait("", snapshot.Portrait),
            NativeCard = WriteCreatorCardBytes(snapshot.Cover, payload, snapshot.Portrait),
            ImportedCardData = sourceGender == member.Gender ? importedCard : null
        };
    }

    internal static byte[] CreateStyleProjectionBase(byte[] nativeCard, byte[] preview) => WriteCreatorCardBytes(preview, NativeFields(nativeCard)[..NativePortraitLengthOffset], []);

    private static byte[] WriteCreatorCardBytes(ReadOnlySpan<byte> cover, ReadOnlySpan<byte> nativeFields, ReadOnlySpan<byte> portrait)
    {
        int portraitLengthOffset = checked(cover.Length + nativeFields.Length);
        int portraitOffset = checked(portraitLengthOffset + sizeof(uint));
        int sizeOffset = checked(portraitOffset + portrait.Length);
        var card = new byte[checked(sizeOffset + NativeLengthBytes)];
        cover.CopyTo(card);
        nativeFields.CopyTo(card.AsSpan(cover.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(card.AsSpan(portraitLengthOffset), (uint)portrait.Length);
        portrait.CopyTo(card.AsSpan(portraitOffset));
        BinaryPrimitives.WriteUInt32LittleEndian(card.AsSpan(sizeOffset), (uint)(V103HeaderSize + portrait.Length + NativeLengthBytes));

        return card;
    }

    private static byte[] DefaultCreatorPayload()
    {
        var payload = new byte[NativePortraitLengthOffset];
        NativeMarker.CopyTo(payload, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(NativeVersionOffset), (uint)NativeVersion.V103);
        // AA2Edit 0x529080: defaults for fields not yet exposed.
        payload.AsSpan(OriginalCardFields.ChestSize, CreatorChestFieldCount).Fill(DefaultCreatorSlider);
        payload[OriginalCardFields.ChestShape] = 1;
        payload[OriginalCardFields.ChestRoundness] = 0;
        payload[OriginalCardFields.ChestSoftness] = 1;
        payload[OriginalCardFields.TanOpacity] = DefaultCreatorTanOpacity;
        payload.AsSpan(NativeEyeNameOffset, NativeNameBytes * NativeEyePathCount).Fill(byte.MaxValue);
        payload.AsSpan(CreatorItemStart, NativeNameBytes * CreatorItemCount).Fill(byte.MaxValue);

        return payload;
    }

    internal static uint ReadCreatorField(ReadOnlySpan<byte> payload, CreatorCardField field) => field.Width == sizeof(uint) ? BinaryPrimitives.ReadUInt32LittleEndian(payload[field.Offset..]) : payload[field.Offset];

    internal static bool HasCreatorAppearanceField(CreatorCardField field) => field.Offset < OriginalCardFields.Intelligence;

    private static void WriteCreatorField(Span<byte> payload, CreatorCardField field, uint number)
    {
        if (field.Width == sizeof(uint))
            BinaryPrimitives.WriteUInt32LittleEndian(payload[field.Offset..], number);
        else if (number <= byte.MaxValue)
            payload[field.Offset] = (byte)number;
        else
            throw new InvalidDataException($"Invalid {field.Label}.");
    }

    internal sealed record CreatorCardField(string Key, string Label, int Offset, int Maximum = 100)
    {
        internal int Width => Offset is OriginalCardFields.SkinColor or OriginalCardFields.PubicColor or OriginalCardFields.EyebrowColor or OriginalCardFields.LeftEyeColor or OriginalCardFields.RightEyeColor or OriginalCardFields.GlassesColor or OriginalCardFields.HairColor or OriginalCardFields.IntelligenceValue or OriginalCardFields.StrengthValue ? sizeof(uint) : sizeof(byte);
    }

    internal sealed record CreatorCardSnapshot
    {
        internal required RosterMember Member { get; init; }

        internal required string Description { get; init; }

        internal required byte[] Cover { get; init; }

        internal required byte[] Portrait { get; init; }

        internal required Dictionary<string, uint> Values { get; init; }

        internal Dictionary<CreatorItem, string> ItemEdits { get; init; } = [];

        internal NativeEyeTexturePaths EyeEdits { get; init; }

        internal NativeEyeTexturePaths NativeEyes { get; init; }
    }
}