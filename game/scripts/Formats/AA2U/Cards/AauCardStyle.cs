using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed record AauCardStyle(string Name)
{
    internal const int PackedBytes = 982;
    private const int NativeGenderOffset = 0x14;
    private const int FigureAndChest = 1;
    private const int BodyColor = 15;
    private const int PubicColor = 23;
    private const int FaceAndEyeGeometry = 33;
    private const int EyeTextureNames = 47;
    private const int EyeColors = 567;
    private const int EyebrowColor = 575;
    private const int EyebrowShape = 579;
    private const int Moles = 581;
    private const int EyelidsAndGlasses = 585;
    private const int LipsAndGlassesColor = 589;
    private const int Hair = 595;
    private const int Clothes = 611;
    private const int PackedOutfitSize = 92;
    private const int PackedOutfitFlags = 8;
    private const int PackedOutfitPalette = 12;
    private const int PackedOutfitShadows = 76;
    private const int NativeOutfitPalette = 8;
    private const int NativeOutfitFlags = 72;
    private const int NativeOutfitShadows = 75;

    private static readonly StyleField[] StyleFields =
    [
        new(0, NativeGenderOffset, 1),
        new(FigureAndChest, OriginalCardFields.Height, BodyColor - FigureAndChest),
        new(BodyColor, OriginalCardFields.SkinColor, OriginalCardFields.PubicColor - OriginalCardFields.SkinColor),
        new(PubicColor, OriginalCardFields.PubicColor, FaceAndEyeGeometry - PubicColor),
        new(FaceAndEyeGeometry, OriginalCardFields.Face, EyeTextureNames - FaceAndEyeGeometry),
        new(EyeColors, OriginalCardFields.LeftEyeColor, EyebrowColor - EyeColors),
        new(EyebrowColor, OriginalCardFields.EyebrowColor, EyebrowShape - EyebrowColor),
        new(EyebrowShape, OriginalCardFields.Eyebrow, Moles - EyebrowShape),
        new(Moles, OriginalCardFields.Mole0, EyelidsAndGlasses - Moles),
        new(EyelidsAndGlasses, OriginalCardFields.Eyelid, LipsAndGlassesColor - EyelidsAndGlasses),
        new(LipsAndGlassesColor, OriginalCardFields.LipColor, Hair - LipsAndGlassesColor),
        new(Hair, OriginalCardFields.Hair0, Clothes - Hair)
    ];

    private static readonly StyleField[] OutfitFields =
    [
        new(0, 0, PackedOutfitFlags),
        new(PackedOutfitPalette, NativeOutfitPalette, PackedOutfitShadows - PackedOutfitPalette),
        new(PackedOutfitFlags, NativeOutfitFlags, NativeOutfitShadows - NativeOutfitFlags),
        new(PackedOutfitShadows, NativeOutfitShadows, PackedOutfitSize - PackedOutfitShadows)
    ];

    internal byte[] NativeData { get; init; } = [];
    internal int Start { get; init; } = -1;
    internal int End { get; init; }
    internal int PackedStart { get; init; } = -1;

    internal byte[] ProjectAppearance(byte[] card)
    {
        byte[] projection = RosterCard.CompactCard(card, -1);
        ProjectFields(projection.AsSpan(RosterCard.CompactPreview.Length));

        return projection;
    }

    internal byte[] ProjectNative(byte[] card)
    {
        if (NativeData.Length == 0)
            return card;

        int preview = RosterCard.PreviewLength(card);

        if (card.Length - preview < WardrobeFormat.Offset + WardrobeFormat.Size)
            throw new InvalidDataException("Truncated character card appearance fields.");

        byte[] projection = card.AsSpan(0, preview + WardrobeFormat.Offset + WardrobeFormat.Size).ToArray();
        ProjectFields(projection.AsSpan(preview));

        return projection;
    }

    internal void ProjectFields(Span<byte> fields)
    {
        if (NativeData.Length == 0)
            return;

        foreach (StyleField field in StyleFields)
            NativeData.AsSpan(field.Packed, field.Length).CopyTo(fields[field.Native..]);

        RosterCard.ProjectStyleEyeTextureNames(NativeData.AsSpan(EyeTextureNames..EyeColors), fields);

        for (var slot = 0; slot < WardrobeFormat.SlotCount; slot++)
        {
            Span<byte> source = NativeData.AsSpan(Clothes + slot * PackedOutfitSize, PackedOutfitSize);
            Span<byte> outfit = fields.Slice(WardrobeFormat.Offset + slot * WardrobeFormat.RecordSize, WardrobeFormat.RecordSize);

            foreach (StyleField field in OutfitFields)
                source.Slice(field.Packed, field.Length).CopyTo(outfit[field.Native..]);
        }
    }

    internal static void CaptureOutfits(WardrobeOutfit[] outfits, Span<byte> packed)
    {
        Span<byte> native = stackalloc byte[WardrobeFormat.Size];
        WardrobeFormat.Encode(outfits, native);
        CaptureOutfits(native, packed);
    }

    internal static byte[] CaptureNative(byte[] card, byte[] previous)
    {
        ReadOnlySpan<byte> native = RosterCard.NativeFields(card);
        byte[] packed = previous.Length == 0 ? new byte[PackedBytes] : previous.ToArray();

        foreach (StyleField field in StyleFields)
            native.Slice(field.Native, field.Length).CopyTo(packed.AsSpan(field.Packed));

        RosterCard.CaptureStyleEyeTextureNames(native, packed.AsSpan(EyeTextureNames..EyeColors));

        CaptureOutfits(native[WardrobeFormat.Offset..], packed);

        return packed;
    }

    private static void CaptureOutfits(ReadOnlySpan<byte> native, Span<byte> packed)
    {
        for (var slot = 0; slot < WardrobeFormat.SlotCount; slot++)
        {
            ReadOnlySpan<byte> outfit = native.Slice(slot * WardrobeFormat.RecordSize, WardrobeFormat.RecordSize);
            Span<byte> target = packed.Slice(Clothes + slot * PackedOutfitSize, PackedOutfitSize);

            foreach (StyleField field in OutfitFields)
                outfit.Slice(field.Native, field.Length).CopyTo(target[field.Packed..]);
        }
    }

    private readonly record struct StyleField(int Packed, int Native, int Length);
}