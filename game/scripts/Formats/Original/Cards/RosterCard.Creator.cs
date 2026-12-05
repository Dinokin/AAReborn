using System.Buffers.Binary;
using System.Collections.Immutable;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Personalities;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int CreatorDescriptionBytes = 512;
    private const int CreatorChestFieldCount = 9;
    private const int CreatorChestShapeOffset = 0x431;
    private const int CreatorChestRoundnessOffset = 0x432;
    private const int CreatorChestSoftnessOffset = 0x437;
    private const int CreatorTanOpacityOffset = 0x446;
    private const int DefaultCreatorSlider = 50;
    private const int DefaultCreatorTanOpacity = 10;
    private const byte MaleLegacyPersonality = 22;
    private const byte FemaleLegacyPersonality = 11;
    private const int CreatorItemCount = 3;
    private const int CreatorItemStart = 0x74b;

    internal sealed record CreatorCardField(
        string Key,
        string Label,
        int Offset,
        int Maximum = 100)
    {
        internal int Width => Offset is OriginalCardFields.SkinColor or OriginalCardFields.PubicColor or OriginalCardFields.EyebrowColor or OriginalCardFields.LeftEyeColor or OriginalCardFields.RightEyeColor or OriginalCardFields.GlassesColor or OriginalCardFields.HairColor or OriginalCardFields.IntelligenceValue or OriginalCardFields.StrengthValue ? sizeof(uint) : sizeof(byte);
    }

    internal sealed record CreatorCardSnapshot
    {
        internal required RosterMember Member
        {
            get; init;
        }
        internal required string Description
        {
            get; init;
        }
        internal required byte[] Cover
        {
            get; init;
        }
        internal required byte[] Portrait
        {
            get; init;
        }
        internal required Dictionary<string, uint> Values
        {
            get; init;
        }
        internal Dictionary<CreatorItem, string> ItemEdits { get; init; } = [];
        internal NativeEyeTexturePaths EyeEdits
        {
            get; init;
        }
        internal NativeEyeTexturePaths NativeEyes
        {
            get; init;
        }
    }

    internal static CreatorCardSnapshot ReadCreator(byte[] card, string filename, IReadOnlyList<CreatorCardField> fields, ExtendedHairSlots? lookHair = null)
    {
        var layout = ReadLayout(card);
        var member = ProjectMember(card, filename, layout);
        int previewLength = layout.PreviewBytes;
        var payload = card.AsSpan(previewLength, layout.NativeBytes);
        var values = new Dictionary<string, uint>(StringComparer.Ordinal);
        var hair = lookHair ?? member.HairForLook(0);
        foreach (var field in fields)
        {
            values[field.Key] = field.Offset switch
            {
                NativePersonalityOffset => (uint)member.Personality,
                >= OriginalCardFields.Hair0 and <= OriginalCardFields.Hair3 => (uint)hair.Resolve(field.Offset - OriginalCardFields.Hair0, payload[field.Offset]),
                _ => ReadCreatorField(payload, field)
            };
        }

        using var cover = new MemoryStream();
        using var writer = new BinaryWriter(cover);
        WritePreviewArtwork(writer, card.AsSpan(0, previewLength));
        writer.Write(card.AsSpan(previewLength - PngChunkOverheadBytes, PngChunkOverheadBytes));

        return new CreatorCardSnapshot
        {
            Member = member with { Wardrobe = WardrobeFile.Decode(payload.Slice(WardrobeFile.Offset, WardrobeFile.Size)) },
            Description = ReadCreatorText(payload.Slice(NativeDescriptionOffset, CreatorDescriptionBytes)),
            Cover = cover.ToArray(),
            Portrait = member.Portrait.Length == 0 ? [] : payload[V103HeaderSize..^NativeLengthBytes].ToArray(),
            Values = values,
            NativeEyes = ReadEyeTexturePaths(payload)
        };
    }

    internal static RosterMember WriteCreator(CreatorCardSnapshot snapshot, IReadOnlyList<CreatorCardField> fields, byte[] importedCard, ExtendedHairSlots importedHair)
    {
        var member = snapshot.Member;
        if (member.Gender is not (0 or 1) || member.Wardrobe!.Length != WardrobeFile.SlotCount)
            throw new InvalidDataException("Invalid character data.");

        byte[] payload;
        byte? sourceGender = null;
        if (importedCard.Length > 0)
        {
            var layout = ReadNativeLayout(importedCard);
            sourceGender = layout.Gender;
            payload = importedCard.AsSpan(layout.PreviewBytes, NativePortraitLengthOffset).ToArray();
        }
        else
        {
            payload = DefaultCreatorPayload();
        }

        payload[NativeGenderOffset] = (byte)member.Gender;
        int personality = member.Personality;
        // DEVIATION: original stores one byte; AAReborn also stores extended IDs in arAp. Reason: larger IDs round-trip while AA2 receives a valid fallback.
        payload[NativePersonalityOffset] = personality <= byte.MaxValue ? (byte)personality : member.Gender == 0 ? MaleLegacyPersonality : FemaleLegacyPersonality;
        var extendedHair = default(ExtendedHairSlots);
        foreach (var field in fields)
        {
            if (field.Offset == NativePersonalityOffset)
                continue;

            uint selection = snapshot.Values[field.Key];
            if (field.Offset is >= OriginalCardFields.Hair0 and <= OriginalCardFields.Hair3 && selection > byte.MaxValue)
            {
                // DEVIATION: original stores one byte; AAReborn saves larger hair IDs in arAp. Reason: retain the selection with a native fallback.
                int part = field.Offset - OriginalCardFields.Hair0;
                int slot = checked((int)selection);
                extendedHair = extendedHair.With(part, slot);
                if (importedHair.At(part) != slot)
                    payload[field.Offset] = ExtendedHairSlots.LegacyFallback;
            }
            else
            {
                WriteCreatorField(payload, field, selection);
            }
        }

        WriteCreatorText(payload.AsSpan(NativeFamilyNameOffset, NativeNameBytes), member.Family);
        WriteCreatorText(payload.AsSpan(NativeGivenNameOffset, NativeNameBytes), member.Given);
        WriteCreatorText(payload.AsSpan(NativeDescriptionOffset, CreatorDescriptionBytes), snapshot.Description);
        foreach (var item in snapshot.ItemEdits)
            WriteCreatorText(payload.AsSpan(CreatorItemOffset(item.Key), NativeNameBytes), item.Value);

        WriteEyeTexturePaths(payload, snapshot.EyeEdits);
        WardrobeFile.Encode(member.Wardrobe, payload.AsSpan(WardrobeFile.Offset, WardrobeFile.Size));

        return member with
        {
            Club = payload[NativeClubOffset],
            ExtendedHair = extendedHair == default ? null : ImmutableDictionary<int, ExtendedHairSlots>.Empty.Add(0, extendedHair),
            Portrait = Convert.ToBase64String(snapshot.Portrait),
            NativeCard = WriteCreatorCardBytes(snapshot.Cover, payload, snapshot.Portrait),
            ImportedCardData = sourceGender == member.Gender ? importedCard : null
        };
    }

    internal static byte[] CreateStyleProjectionBase(byte[] nativeCard, byte[] preview)
    {
        return WriteCreatorCardBytes(preview, NativeFields(nativeCard)[..NativePortraitLengthOffset], []);
    }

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
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(NativeVersionOffset), NativeCardVersion);
        // AA2Edit 0x529080: defaults for fields not yet exposed.
        payload.AsSpan(NativeChestSizeOffset, CreatorChestFieldCount).Fill(DefaultCreatorSlider);
        payload[CreatorChestShapeOffset] = 1;
        payload[CreatorChestRoundnessOffset] = 0;
        payload[CreatorChestSoftnessOffset] = 1;
        payload[CreatorTanOpacityOffset] = DefaultCreatorTanOpacity;
        payload.AsSpan(NativeEyeNameOffset, NativeNameBytes * NativeEyePathCount).Fill(byte.MaxValue);
        payload.AsSpan(CreatorItemStart, NativeNameBytes * CreatorItemCount).Fill(byte.MaxValue);

        return payload;
    }

    internal static ReadOnlySpan<byte> NativeFields(ReadOnlySpan<byte> card)
    {
        return card[PreviewLength(card)..];
    }

    internal static byte CardGender(ReadOnlySpan<byte> card)
    {
        return NativeFields(card)[NativeGenderOffset];
    }

    internal static uint ReadCreatorField(ReadOnlySpan<byte> payload, CreatorCardField field)
    {
        return field.Width == sizeof(uint) ? BinaryPrimitives.ReadUInt32LittleEndian(payload[field.Offset..]) : payload[field.Offset];
    }

    internal static bool HasCreatorAppearanceField(CreatorCardField field)
    {
        return field.Offset < NativeIntelligenceTier;
    }

    private static void WriteCreatorField(Span<byte> payload, CreatorCardField field, uint number)
    {
        if (field.Width == sizeof(uint))
        {
            BinaryPrimitives.WriteUInt32LittleEndian(payload[field.Offset..], number);
        }
        else if (number <= byte.MaxValue)
        {
            payload[field.Offset] = (byte)number;
        }
        else
        {
            throw new InvalidDataException($"Invalid {field.Label}.");
        }
    }

    internal static string ReadCreatorItem(ReadOnlySpan<byte> card, CreatorItem item)
    {
        return ReadCreatorText(NativeFields(card).Slice(CreatorItemOffset(item), NativeNameBytes));
    }

    internal static string ReadCreatorItemStorageName(ReadOnlySpan<byte> card, CreatorItem item)
    {
        return ReadStorageName(card.Slice(PreviewLength(card) + CreatorItemOffset(item), NativeNameBytes));
    }

    internal static byte[] WithCreatorItemStorageName(byte[] card, CreatorItem item, string storageName)
    {
        var updated = (byte[])card.Clone();
        var field = CreatorItemField(updated, item);
        // DEVIATION: original copies without checking the field length; now bounds the copy to the item field.
        // The script replaces the bytes through the first NUL and preserves the remaining field.
        int length = 0;
        while (length < field.Length - 1 && length < storageName.Length && storageName[length] != '\0')
        {
            field[length] = (byte)(storageName[length] ^ byte.MaxValue);
            length++;
        }

        field[length] = byte.MaxValue;

        return updated;
    }

    internal static void ExchangeCreatorItems(byte[] first, byte[] second, CreatorItem item)
    {
        var firstField = CreatorItemField(first, item);
        var secondField = CreatorItemField(second, item);
        var previousFirst = firstField.ToArray();
        secondField.CopyTo(firstField);
        previousFirst.CopyTo(secondField);
    }

    private static Span<byte> CreatorItemField(Span<byte> card, CreatorItem item)
    {
        return card.Slice(PreviewLength(card) + CreatorItemOffset(item), NativeNameBytes);
    }

    private static int CreatorItemOffset(CreatorItem item)
    {
        if (!Enum.IsDefined(item))
            throw new ArgumentOutOfRangeException(nameof(item));

        return CreatorItemStart + (int)item * NativeNameBytes;
    }

    private static void WriteCreatorText(Span<byte> target, ReadOnlySpan<char> unicodeText)
    {
        target.Fill(byte.MaxValue);
        // Unicode lives losslessly in the editor document; this is only the legacy runtime adapter.
        int writtenByteCount = 0;
        foreach (var rune in unicodeText.EnumerateRunes())
        {
            byte[] bytes = ShiftJis.GetBytes(rune.ToString());
            if (writtenByteCount + bytes.Length >= target.Length)
            {
                break;
            }

            foreach (byte b in bytes)
            {
                target[writtenByteCount++] = (byte)(b ^ byte.MaxValue);
            }
        }
    }

    private static string ReadCreatorText(ReadOnlySpan<byte> bytes)
    {
        int length = bytes.IndexOf(byte.MaxValue);
        if (length < 0)
            length = bytes.Length;

        Span<byte> decoded = length <= CreatorDescriptionBytes ? stackalloc byte[length] : new byte[length];
        for (int index = 0; index < length; index++)
            decoded[index] = (byte)~bytes[index];

        return ShiftJis.GetString(decoded);
    }
}
