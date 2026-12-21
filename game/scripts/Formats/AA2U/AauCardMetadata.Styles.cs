using System.Text;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int EnumerateStyles = -1;
    internal const int MaximumStyleNameLength = StyleNameBytes / sizeof(char) - 1;

    internal static IReadOnlyList<AauCardStyle> ReadStyles(byte[] card) => ReadStyleLayout(RosterCard.AauChunkMemory(card, RosterCard.PreviewLength(card)))?.Records ?? [];

    internal static RosterMember ApplyWardrobes(RosterMember member, IReadOnlyList<WardrobeStyle> looks)
    {
        RosterMember edited = member with
        {
            Wardrobe = looks[0].Outfits
        };

        byte[] source = member.ImportedCardData ?? member.NativeCard!;
        int preview = RosterCard.PreviewLength(source);
        ReadOnlyMemory<byte> chunk = RosterCard.AauChunkMemory(source, preview);

        if (looks.Count == 1 && chunk.IsEmpty)
            return edited;

        IReadOnlyList<AauCardStyle> styles = ReadStyleLayout(chunk)?.Records ?? [];

        if (looks.Count == 1 && (styles.Count == 0 || styles[0].PackedStart < 0))
            return edited;

        byte[] native = member.NativeCard!;
        int nativePreview = RosterCard.PreviewLength(native);

        // Updating an existing style must leave the other style and module records intact.
        if (looks.Count <= styles.Count && (looks.Count == 1 || styles.All(static style => style.PackedStart >= 0)))
        {
            byte[] metadata = chunk.Span[TagPrefixBytes..^TagBytes].ToArray();

            for (var index = 0; index < looks.Count; index++)
                AauCardStyle.CaptureOutfits(looks[index].Outfits, metadata.AsSpan(styles[index].PackedStart + TagBytes, AauCardStyle.PackedBytes));

            return edited with
            {
                NativeCard = ReplaceMetadata(native, nativePreview, metadata),
                ImportedCardData = null
            };
        }

        int wardrobeStart = nativePreview + WardrobeFile.Offset;
        byte[] projection = native.AsSpan(0, wardrobeStart + WardrobeFile.Size).ToArray();
        var alternates = new List<AauStyleWrite>(looks.Count - 1);

        for (var index = 1; index < looks.Count; index++)
        {
            WardrobeStyle look = looks[index];
            AauCardStyle? original = styles.Count > 0 ? styles[look.Source] : null;
            byte[] packed = original is { NativeData.Length: > 0 } ? original.NativeData.ToArray() : AauCardStyle.CaptureNative(native, []);
            AauCardStyle.CaptureOutfits(look.Outfits, packed);
            byte[] appearance = original is null ? [] : CreateMetadataChunk(StyleMetadata(source, original));
            alternates.Add(new AauStyleWrite(look.Name, packed, appearance));
        }

        WardrobeFile.Encode(looks[0].Outfits, projection.AsSpan(wardrobeStart));
        byte[] rewritten = WriteStyles(chunk, projection, alternates);
        byte[] updated = ReplaceMetadata(native, nativePreview, rewritten.AsSpan(TagPrefixBytes, rewritten.Length - PngChunkOverheadBytes));

        return edited with
        {
            NativeCard = updated,
            ImportedCardData = null
        };
    }

    internal static byte[] ProjectStyleCard(byte[] original, byte[] projectionBase, AauCardStyle style)
    {
        byte[] card = ReplaceMetadata(projectionBase, RosterCard.PreviewLength(projectionBase), StyleMetadata(original, style));
        style.ProjectFields(card.AsSpan(RosterCard.PreviewLength(card)));

        return card;
    }

    private static byte[] StyleMetadata(byte[] original, AauCardStyle style)
    {
        ReadOnlySpan<byte> metadata = RosterCard.AauChunkFromCard(original)[TagPrefixBytes..^TagBytes];
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(metadata[..VersionTagBytes]);
        int start = style.Start >= 0 ? style.Start + TagBytes + StyleNameBytes : EndOfBlobList(metadata, true);

        if (style.PackedStart >= 0)
        {
            writer.Write(metadata[start..style.PackedStart]);
            start = style.PackedStart + TagBytes + AauCardStyle.PackedBytes;
        }

        writer.Write(metadata[start..style.End]);

        return stream.ToArray();
    }

    internal static byte[] WriteStyles(ReadOnlyMemory<byte> chunk, byte[] defaultCard, IReadOnlyList<AauStyleWrite> alternates)
    {
        StyleWalk? layout = ReadStyleLayout(chunk);

        if (layout is null && alternates.Count == 0)
            return chunk.ToArray();

        if (layout is null && !chunk.IsEmpty)
            throw new InvalidDataException("This card's AA2U styles cannot be edited.");

        ReadOnlySpan<byte> metadata = chunk.IsEmpty ? NewMetadata() : chunk.Span[TagPrefixBytes..^TagBytes];
        AauCardStyle? original = layout?.Records[0];

        if (layout is { Records.Count: 1 } && original is { PackedStart: < 0 } && alternates.Count == 0)
            return chunk.ToArray();

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int defaultEnd = original?.End ?? metadata.Length;
        var defaultStart = 0;

        if (alternates.Count > 0 && (original is null || original.Start < 0))
        {
            defaultStart = EndOfBlobList(metadata, true);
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

        foreach (AauStyleWrite alternate in alternates)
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

    private static string ReadStyleName(BinaryReader reader) =>
        // DEVIATION: original widened only the low byte of each style-name code unit; now use full UTF-16. Reason: retain the authored name.
        BinaryFormat.ReadUnicodeName(ReadBytes(reader, StyleNameBytes));

    private static StyleWalk? ReadStyleLayout(ReadOnlyMemory<byte> chunk)
    {
        if (chunk.IsEmpty || !chunk.Span[TagPrefixBytes..^TagBytes].StartsWith("sreV"u8))
            return null;

        using var reader = new BinaryReader(BinaryFormat.Open(chunk[TagPrefixBytes..^TagBytes]));
        var walk = new StyleWalk(EnumerateStyles);

        var parsed = new AauCardMetadata
        {
            _styleWalk = walk
        };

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
        internal List<AauCardStyle> Records { get; } = [new(DefaultStyleName)];

        internal void ReadName(string name, int start)
        {
            if (name == DefaultStyleName)
            {
                if (RequestedIndex == EnumerateStyles && Index == 0)
                    Records[0] = Records[0] with
                    {
                        Start = start
                    };

                return;
            }

            if (RequestedIndex == EnumerateStyles)
            {
                Finish(start);

                Records.Add(new AauCardStyle(name)
                {
                    Start = start
                });
            }

            Index++;
        }

        internal void ReadNativeData(byte[] nativeData, int start)
        {
            Records[Index] = Records[Index] with
            {
                NativeData = nativeData,
                PackedStart = start
            };
        }

        internal void Finish(int end)
        {
            Records[Index] = Records[Index] with
            {
                End = end
            };
        }
    }
}

internal sealed record WardrobeStyle(string Name, int Source, WardrobeOutfit[] Outfits);
internal sealed record AauStyleWrite(string Name, byte[] NativeData, byte[] Chunk);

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

    private static readonly StyleField[] OutfitFields = [new(0, 0, PackedOutfitFlags), new(PackedOutfitPalette, NativeOutfitPalette, PackedOutfitShadows - PackedOutfitPalette), new(PackedOutfitFlags, NativeOutfitFlags, NativeOutfitShadows - NativeOutfitFlags), new(PackedOutfitShadows, NativeOutfitShadows, PackedOutfitSize - PackedOutfitShadows)];

    internal byte[] NativeData { get; init; } = [];
    internal int Start { get; init; } = -1;
    internal int End { get; init; }
    internal int PackedStart { get; init; } = -1;

    internal byte[] ProjectAppearance(byte[] card)
    {
        if (NativeData.Length == 0)
            return card;

        byte[] projection = RosterCard.CompactPlanningCard(card, -1);
        ProjectFields(projection.AsSpan(RosterCard.CompactPreview.Length));

        return projection;
    }

    internal byte[] ProjectNative(byte[] card)
    {
        if (NativeData.Length == 0)
            return card;

        int preview = RosterCard.PreviewLength(card);

        if (card.Length - preview < WardrobeFile.Offset + WardrobeFile.Size)
            throw new InvalidDataException("Truncated character card appearance fields.");

        byte[] projection = card.AsSpan(0, preview + WardrobeFile.Offset + WardrobeFile.Size).ToArray();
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

        for (var slot = 0; slot < WardrobeFile.SlotCount; slot++)
        {
            Span<byte> source = NativeData.AsSpan(Clothes + slot * PackedOutfitSize, PackedOutfitSize);
            Span<byte> outfit = fields.Slice(WardrobeFile.Offset + slot * WardrobeFile.RecordSize, WardrobeFile.RecordSize);

            foreach (StyleField field in OutfitFields)
                source.Slice(field.Packed, field.Length).CopyTo(outfit[field.Native..]);
        }
    }

    internal static void CaptureOutfits(WardrobeOutfit[] outfits, Span<byte> packed)
    {
        Span<byte> native = stackalloc byte[WardrobeFile.Size];
        WardrobeFile.Encode(outfits, native);
        CaptureOutfits(native, packed);
    }

    internal static byte[] CaptureNative(byte[] card, byte[] previous)
    {
        ReadOnlySpan<byte> native = RosterCard.NativeFields(card);
        byte[] packed = previous.Length == 0 ? new byte[PackedBytes] : previous.ToArray();

        foreach (StyleField field in StyleFields)
            native.Slice(field.Native, field.Length).CopyTo(packed.AsSpan(field.Packed));

        RosterCard.CaptureStyleEyeTextureNames(native, packed.AsSpan(EyeTextureNames..EyeColors));

        CaptureOutfits(native[WardrobeFile.Offset..], packed);

        return packed;
    }

    private static void CaptureOutfits(ReadOnlySpan<byte> native, Span<byte> packed)
    {
        for (var slot = 0; slot < WardrobeFile.SlotCount; slot++)
        {
            ReadOnlySpan<byte> outfit = native.Slice(slot * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
            Span<byte> target = packed.Slice(Clothes + slot * PackedOutfitSize, PackedOutfitSize);

            foreach (StyleField field in OutfitFields)
                outfit.Slice(field.Native, field.Length).CopyTo(target[field.Packed..]);
        }
    }

    private readonly record struct StyleField(int Packed, int Native, int Length);
}