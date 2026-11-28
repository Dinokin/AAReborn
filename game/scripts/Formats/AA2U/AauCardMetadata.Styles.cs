using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int EnumerateStyles = -1;

    internal static IReadOnlyList<AauCardStyle> ReadStyles(byte[] card)
    {
        try
        {
            using var reader = OpenVersionedData(card);
            if (reader is null)
                return [];

            var walk = new StyleWalk(EnumerateStyles);
            var metadata = new AauCardMetadata { _styleWalk = walk };
            metadata.ReadTags(reader);

            return metadata._assetVersion is LegacyModuleVersion or SupportedVersion ? walk.Records : [];
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return [];
        }
    }

    private sealed class StyleWalk(int requestedIndex)
    {
        internal int RequestedIndex { get; } = requestedIndex;
        internal int Index { get; private set; }
        internal List<AauCardStyle> Records { get; } = [new("(default)", [])];

        internal void ReadName(string storedName)
        {
            // DEVIATION: original widened only the low byte of each style-name code unit; now use the full UTF-16 name. Reason: retain the authored name for non-ASCII style lookup.
            var name = storedName.Split('\0', 2)[0];
            if (name == Records[0].Name)
                return;

            if (RequestedIndex == EnumerateStyles)
                Records.Add(new AauCardStyle(name, []));

            Index++;
        }

        internal void ReadNativeData(byte[] data)
        {
            Records[Index] = Records[Index] with { NativeData = data };
        }
    }
}

internal sealed record AauCardStyle(string Name, byte[] NativeData)
{
    private const int NativeGenderOffset = 0x14;
    private const int FigureAndChest = 1;
    private const int BodyColor = 15;
    private const int PubicColor = 23;
    private const int FaceAndEyeGeometry = 33;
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

    internal byte[] ProjectNative(byte[] card)
    {
        if (NativeData.Length == 0)
            return card;

        var preview = RosterCard.PreviewLength(card);
        if (card.Length - preview < WardrobeFile.Offset + WardrobeFile.Size)
            throw new InvalidDataException("Truncated character card appearance fields.");

        var projection = card.AsSpan(0, preview + WardrobeFile.Offset + WardrobeFile.Size).ToArray();
        var fields = projection.AsSpan(preview);
        var data = NativeData.AsSpan();
        fields[NativeGenderOffset] = data[0];
        data[FigureAndChest..BodyColor].CopyTo(fields[OriginalCardFields.Height..]);
        data.Slice(BodyColor, OriginalCardFields.PubicColor - OriginalCardFields.SkinColor).CopyTo(fields[OriginalCardFields.SkinColor..]);
        data[PubicColor..FaceAndEyeGeometry].CopyTo(fields[OriginalCardFields.PubicColor..]);
        data[FaceAndEyeGeometry..EyeColors].CopyTo(fields[OriginalCardFields.Face..]);
        data[EyeColors..EyebrowColor].CopyTo(fields[OriginalCardFields.LeftEyeColor..]);
        data[EyebrowColor..EyebrowShape].CopyTo(fields[OriginalCardFields.EyebrowColor..]);
        data[EyebrowShape..Moles].CopyTo(fields[OriginalCardFields.Eyebrow..]);
        data[Moles..EyelidsAndGlasses].CopyTo(fields[OriginalCardFields.Mole0..]);
        data[EyelidsAndGlasses..LipsAndGlassesColor].CopyTo(fields[OriginalCardFields.Eyelid..]);
        data[LipsAndGlassesColor..Hair].CopyTo(fields[OriginalCardFields.LipColor..]);
        data[Hair..Clothes].CopyTo(fields[OriginalCardFields.Hair0..]);
        for (var slot = 0; slot < WardrobeFile.SlotCount; slot++)
        {
            var source = data.Slice(Clothes + slot * PackedOutfitSize, PackedOutfitSize);
            var outfit = fields.Slice(WardrobeFile.Offset + slot * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
            source[..PackedOutfitFlags].CopyTo(outfit);
            source[PackedOutfitPalette..PackedOutfitShadows].CopyTo(outfit[NativeOutfitPalette..]);
            source.Slice(PackedOutfitFlags, NativeOutfitShadows - NativeOutfitFlags).CopyTo(outfit[NativeOutfitFlags..]);
            source[PackedOutfitShadows..].CopyTo(outfit[NativeOutfitShadows..]);
        }

        return projection;
    }
}
