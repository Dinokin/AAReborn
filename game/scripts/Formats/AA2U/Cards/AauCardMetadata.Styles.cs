using System.Text;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Images;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed partial class AauCardMetadata
{
    private const int EnumerateStyles = -1;
    internal const int MaximumStyleNameLength = StyleNameBytes / sizeof(char) - 1;
    internal const string DefaultStyleName = "(default)";
    private const int StyleNameBytes = 64;

    private StyleWalk? _styleWalk;

    internal static IReadOnlyList<AauCardStyle> ReadStyles(byte[] card) => ReadStyleLayout(AauCardEnvelope.AauChunkMemory(card, RosterCard.PreviewLength(card)))?.Records ?? [];

    internal static RosterMember ApplyWardrobes(RosterMember member, IReadOnlyList<WardrobeStyle> looks)
    {
        RosterMember edited = member with
        {
            Wardrobe = looks[0].Outfits
        };

        byte[] source = member.ImportedCardData ?? member.NativeCard!;
        int preview = RosterCard.PreviewLength(source);
        ReadOnlyMemory<byte> chunk = AauCardEnvelope.AauChunkMemory(source, preview);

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

        int wardrobeStart = nativePreview + WardrobeFormat.Offset;
        byte[] projection = native.AsSpan(0, wardrobeStart + WardrobeFormat.Size).ToArray();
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

        WardrobeFormat.Encode(looks[0].Outfits, projection.AsSpan(wardrobeStart));
        byte[] rewritten = WriteStyles(chunk, projection, alternates);
        byte[] updated = ReplaceMetadata(native, nativePreview, rewritten.AsSpan(TagPrefixBytes, rewritten.Length - PngFormat.ChunkOverheadBytes));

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
        ReadOnlySpan<byte> metadata = AauCardEnvelope.AauChunkFromCard(original)[TagPrefixBytes..^TagBytes];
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
                writer.Write(alternate.Chunk.AsSpan(TagPrefixBytes + VersionTagBytes, alternate.Chunk.Length - PngFormat.ChunkOverheadBytes - VersionTagBytes));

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

        return parsed._metadataVersion is LegacyModuleVersion or SupportedVersion ? walk : null;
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

internal sealed record AauStyleWrite(string Name, byte[] NativeData, byte[] Chunk);