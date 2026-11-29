using System.Text;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int EnumerateStyles = -1;
    internal const int MaximumStyleNameLength = StyleNameBytes / sizeof(char) - 1;

    internal static IReadOnlyList<AauCardStyle> ReadStyles(byte[] card)
    {
        return ReadStyleLayout(CardStyleChunk(card))?.Records ?? [];
    }

    internal static byte[] ProjectStyleCard(byte[] original, byte[] projectionBase, AauCardStyle style)
    {
        var metadata = CardStyleChunk(original)[TagPrefixBytes..^TagBytes];
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(metadata[..VersionTagBytes]);
        int start = style.Start >= 0 ? style.Start + TagBytes + StyleNameBytes : EndOfBlobList(metadata, allowLegacy: true);
        if (style.PackedStart >= 0)
        {
            writer.Write(metadata[start..style.PackedStart]);
            start = style.PackedStart + TagBytes + AauCardStyle.PackedBytes;
        }
        writer.Write(metadata[start..style.End]);
        var card = ReplaceMetadata(projectionBase, RosterCard.PreviewLength(projectionBase), stream.GetBuffer().AsSpan(0, (int)stream.Length));
        style.ProjectFields(card.AsSpan(RosterCard.PreviewLength(card)));

        return card;
    }

    internal static byte[] WriteStyles(ReadOnlySpan<byte> chunk, byte[] defaultCard, IReadOnlyList<AauStyleWrite> alternates)
    {
        var layout = ReadStyleLayout(chunk);
        if (layout is null && alternates.Count == 0)
            return chunk.ToArray();
        if (layout is null && !chunk.IsEmpty)
            throw new InvalidDataException("This card's AA2U styles cannot be edited.");

        var metadata = chunk.IsEmpty ? NewMetadata() : chunk[TagPrefixBytes..^TagBytes];
        var original = layout?.Records[0];
        if (layout is { Records.Count: 1 } && original is { PackedStart: < 0 } && alternates.Count == 0)
            return chunk.ToArray();

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int defaultEnd = original?.End ?? metadata.Length;
        int defaultStart = 0;
        if (alternates.Count > 0 && (original is null || original.Start < 0))
        {
            defaultStart = EndOfBlobList(metadata, allowLegacy: true);
            writer.Write(metadata[..defaultStart]);
            WriteStyleName(writer, DefaultStyleName);
        }
        if (original is { PackedStart: >= 0 })
        {
            writer.Write(metadata[defaultStart..original.PackedStart]);
            WriteStyleData(writer, AauCardStyle.CaptureNative(defaultCard, original.NativeData));
            writer.Write(metadata[(original.PackedStart + TagBytes + AauCardStyle.PackedBytes)..defaultEnd]);
        }
        else
        {
            writer.Write(metadata[defaultStart..defaultEnd]);
            if (alternates.Count > 0)
                WriteStyleData(writer, AauCardStyle.CaptureNative(defaultCard, []));
        }

        foreach (var alternate in alternates)
        {
            WriteStyleName(writer, alternate.Name);
            if (alternate.Chunk.Length > 0)
                writer.Write(alternate.Chunk.AsSpan(TagPrefixBytes + VersionTagBytes, alternate.Chunk.Length - PngChunkOverheadBytes - VersionTagBytes));
            WriteStyleData(writer, alternate.NativeData);
        }
        writer.Write(metadata[(layout?.Records[^1].End ?? defaultEnd)..]);

        return CreateMetadataChunk(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    private static void WriteStyleName(BinaryWriter writer, string name)
    {
        Span<byte> encoded = stackalloc byte[StyleNameBytes];
        encoded.Clear();
        Encoding.Unicode.GetBytes(name, encoded);
        writer.Write("SSUA"u8);
        writer.Write(encoded);
    }

    private static void WriteStyleData(BinaryWriter writer, byte[] packed)
    {
        writer.Write("SDUA"u8);
        writer.Write(packed);
    }

    private static ReadOnlySpan<byte> CardStyleChunk(byte[] card)
    {
        return RosterCard.AauChunk(card.AsSpan(0, RosterCard.PreviewLength(card)));
    }

    private static string ReadStyleName(BinaryReader reader)
    {
        // DEVIATION: original widened only the low byte of each style-name code unit; now use full UTF-16. Reason: retain the authored name.
        return Encoding.Unicode.GetString(ReadBytes(reader, StyleNameBytes)).Split('\0', 2)[0];
    }

    private static StyleWalk? ReadStyleLayout(ReadOnlySpan<byte> chunk)
    {
        if (chunk.IsEmpty || !chunk[TagPrefixBytes..^TagBytes].StartsWith("sreV"u8))
            return null;

        using var reader = new BinaryReader(new MemoryStream(chunk[TagPrefixBytes..^TagBytes].ToArray(), false));
        var walk = new StyleWalk(EnumerateStyles);
        var parsed = new AauCardMetadata { _styleWalk = walk };
        try
        {
            parsed.ReadTags(reader);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
        walk.Finish(parsed._parsedEnd);

        return parsed._assetVersion is LegacyModuleVersion or SupportedVersion ? walk : null;
    }

    private sealed class StyleWalk(int requestedIndex)
    {
        internal int RequestedIndex { get; } = requestedIndex;
        internal int Index { get; private set; }
        internal List<AauCardStyle> Records { get; } = [new(DefaultStyleName, [])];

        internal void ReadName(string name, int start)
        {
            if (name == DefaultStyleName)
            {
                if (RequestedIndex == EnumerateStyles && Index == 0)
                    Records[0] = Records[0] with { Start = start };

                return;
            }

            if (RequestedIndex == EnumerateStyles)
            {
                Finish(start);
                Records.Add(new AauCardStyle(name, []) { Start = start });
            }

            Index++;
        }

        internal void ReadNativeData(byte[] nativeData, int start)
        {
            Records[Index] = Records[Index] with { NativeData = nativeData, PackedStart = start };
        }

        internal void Finish(int end)
        {
            Records[Index] = Records[Index] with { End = end };
        }
    }
}

internal sealed record AauStyleWrite(string Name, byte[] NativeData, byte[] Chunk);

internal sealed record AauCardStyle(string Name, byte[] NativeData)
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
    internal int Start { get; init; } = -1;
    internal int End { get; init; }
    internal int PackedStart { get; init; } = -1;

    private readonly record struct StyleField(int Packed, int Native, int Length);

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

    internal byte[] ProjectNative(byte[] card)
    {
        if (NativeData.Length == 0)
            return card;

        var preview = RosterCard.PreviewLength(card);
        if (card.Length - preview < WardrobeFile.Offset + WardrobeFile.Size)
            throw new InvalidDataException("Truncated character card appearance fields.");

        var projection = card.AsSpan(0, preview + WardrobeFile.Offset + WardrobeFile.Size).ToArray();
        ProjectFields(projection.AsSpan(preview));

        return projection;
    }

    internal void ProjectFields(Span<byte> fields)
    {
        if (NativeData.Length == 0)
            return;

        foreach (var field in StyleFields)
            NativeData.AsSpan(field.Packed, field.Length).CopyTo(fields[field.Native..]);

        RosterCard.ProjectStyleEyeTextureNames(NativeData.AsSpan(EyeTextureNames..EyeColors), fields);

        for (var slot = 0; slot < WardrobeFile.SlotCount; slot++)
        {
            var source = NativeData.AsSpan(Clothes + slot * PackedOutfitSize, PackedOutfitSize);
            var outfit = fields.Slice(WardrobeFile.Offset + slot * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
            foreach (var field in OutfitFields)
                source.Slice(field.Packed, field.Length).CopyTo(outfit[field.Native..]);
        }
    }

    internal static byte[] CaptureNative(byte[] card, byte[] previous)
    {
        var native = RosterCard.NativeFields(card);
        var packed = previous.Length == 0 ? new byte[PackedBytes] : previous.ToArray();
        foreach (var field in StyleFields)
            native.Slice(field.Native, field.Length).CopyTo(packed.AsSpan(field.Packed));

        RosterCard.CaptureStyleEyeTextureNames(native, packed.AsSpan(EyeTextureNames..EyeColors));

        for (int slot = 0; slot < WardrobeFile.SlotCount; slot++)
        {
            var outfit = native.Slice(WardrobeFile.Offset + slot * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
            var target = packed.AsSpan(Clothes + slot * PackedOutfitSize, PackedOutfitSize);
            foreach (var field in OutfitFields)
                outfit.Slice(field.Native, field.Length).CopyTo(target[field.Packed..]);
        }

        return packed;
    }
}
