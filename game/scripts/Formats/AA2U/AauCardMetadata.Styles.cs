using System.Buffers.Binary;
using System.Text;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed record AauStyle(
    string Name,
    byte[]? Data = null,
    int MetadataOffset = 0,
    int ContentOffset = 0);

internal sealed partial class AauCardMetadata
{
    internal static int StyleGender(byte[] style)
    {
        return style[0];
    }

    private const int StyleWardrobeOffset = 611;
    private const int StyleOutfitSize = 92;
    private const int StyleEyePathsOffset = 47;
    private const int NativeEyePathsOffset = 0x456;
    private const int EyePathLength = 260;
    private const int EyePathCount = 2;
    private const int EyeFieldCount = 2;
    private const int NativeGenderOffset = 0x14;
    internal const int MaximumStyleNameLength = DefaultStyleBytes / sizeof(char) - 1;
    private readonly List<AauStyle> _styles = [new(DefaultStyle)];
    private readonly Dictionary<int, int> _styleInsertionOffsets = [];

    private readonly record struct StyleField(int StyleOffset, int NativeOffset, int Length);

    private static readonly StyleField BodyStyle = new(1, RosterCard.NativeHeightOffset, 20);

    private static readonly StyleField[] StyleFields =
    [
        BodyStyle,
        new(23, 0x43e, 24),
        new(567, 0x664, 8),
        new(575, 0x660, 4),
        new(579, 0x65e, 2),
        new(581, 0x670, 4),
        new(585, 0x66c, 4),
        new(589, 0x674, 6),
        new(595, 0x67a, 16)
    ];

    private static readonly StyleField[] OutfitFields =
    [
        new(0, 0, 8),
        new(12, 8, 60),
        new(80, 68, 4),
        new(8, 72, 3),
        new(72, 75, 8),
        new(84, 83, 8)
    ];

    internal IReadOnlyList<AauStyle> Styles => _styles;

    private void AdvanceStylePreamble(int style, int start, int end)
    {
        if (style == 0 && _styles[0].ContentOffset == start)
            _styles[0] = _styles[0] with
            {
                ContentOffset = end
            };
    }

    private static string ReadStyleName(byte[] bytes)
    {
        string name = Encoding.Unicode.GetString(bytes);
        int terminator = name.IndexOf('\0');

        return terminator < 0 ? name : name[..terminator];
    }

    internal static bool IsStyleField(int nativeOffset)
    {
        foreach (var field in StyleFields)
        {
            if (nativeOffset >= field.NativeOffset && nativeOffset < field.NativeOffset + field.Length)
                return true;
        }

        return false;
    }

    internal static int StyleBodyByte(ReadOnlySpan<byte> style, OriginalCardFields.BodyField field)
    {
        return style[BodyStyle.StyleOffset + (int)field - BodyStyle.NativeOffset];
    }

    internal static void ApplyStyle(ReadOnlySpan<byte> style, Span<byte> native)
    {
        foreach (var field in StyleFields)
            style.Slice(field.StyleOffset, field.Length).CopyTo(native[field.NativeOffset..]);

        for (int index = 0; index < EyePathCount; index++)
        {
            int offset = index * EyePathLength;
            var source = style.Slice(StyleEyePathsOffset + offset, EyePathLength);
            var target = native.Slice(NativeEyePathsOffset + offset, EyePathLength);
            CopyEyePath(source, target, 0, byte.MaxValue);
        }

        for (int index = 0; index < WardrobeFile.SlotCount; index++)
        {
            int styleOffset = StyleWardrobeOffset + index * StyleOutfitSize;
            int nativeOffset = WardrobeFile.Offset + index * WardrobeFile.RecordSize;
            foreach (var field in OutfitFields)
            {
                var source = style.Slice(styleOffset + field.StyleOffset, field.Length);
                source.CopyTo(native[(nativeOffset + field.NativeOffset)..]);
            }
        }
    }

    internal static byte[] CaptureStyle(ReadOnlySpan<byte> native, ReadOnlySpan<byte> original)
    {
        byte[] style = original.IsEmpty ? new byte[StyleDataBytes] : original.ToArray();
        style[0] = native[NativeGenderOffset];
        foreach (var field in StyleFields)
        {
            var target = style.AsSpan(field.StyleOffset, field.Length);
            native.Slice(field.NativeOffset, field.Length).CopyTo(target);
        }

        for (int index = 0; index < EyePathCount; index++)
        {
            int offset = index * EyePathLength;
            int enabledOffset = NativeEyePathsOffset - EyeFieldCount + index;
            if (native[enabledOffset] == 0)
                continue;

            var source = native.Slice(NativeEyePathsOffset + offset, EyePathLength);
            var target = style.AsSpan(StyleEyePathsOffset + offset, EyePathLength);
            CopyEyePath(source, target, byte.MaxValue, 0);
        }

        for (int index = 0; index < WardrobeFile.SlotCount; index++)
        {
            int styleOffset = StyleWardrobeOffset + index * StyleOutfitSize;
            int nativeOffset = WardrobeFile.Offset + index * WardrobeFile.RecordSize;
            foreach (var field in OutfitFields)
            {
                var target = style.AsSpan(styleOffset + field.StyleOffset, field.Length);
                native.Slice(nativeOffset + field.NativeOffset, field.Length).CopyTo(target);
            }
        }

        return style;
    }

    internal static byte[] CopyStyle(
        byte[] card,
        int sourceIndex,
        string name,
        ReadOnlySpan<byte> native)
    {
        int preview = RosterCard.PreviewLength(card);
        var original = RosterCard.AauChunk(card.AsSpan(0, preview));
        var parsed = original.IsEmpty ? new AauCardMetadata() : ReadStyle(card, preview, sourceIndex, loadAssets: false);
        if (parsed is null || (!original.IsEmpty && parsed._assetVersion != SupportedVersion))
            throw new InvalidDataException("Could not read this card's AA2U styles.");

        ValidateStyleName(name, parsed.Styles);
        ReadOnlySpan<byte> metadata = original.IsEmpty ? NewMetadata() : original[TagPrefixBytes..^TagBytes];
        var style = parsed.Styles[sourceIndex];
        int sourceStart = original.IsEmpty ? metadata.Length : style.ContentOffset;
        int sourceEnd = parsed._styleInsertionOffsets.GetValueOrDefault(sourceIndex, metadata.Length);
        byte[] styleBlock = metadata[sourceStart..sourceEnd].ToArray();
        byte[] data = CaptureStyle(native, style.Data);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int insert = parsed._styleInsertionOffsets.GetValueOrDefault(parsed.Styles.Count - 1, metadata.Length);
        if (parsed.Styles[0].Data is null)
        {
            int defaultEnd = parsed._styleInsertionOffsets.GetValueOrDefault(0, metadata.Length);
            writer.Write(metadata[..defaultEnd]);
            if (original.IsEmpty)
                WriteStyleName(writer, DefaultStyle);

            WriteStyleData(writer, data);
            writer.Write(metadata[defaultEnd..insert]);
        }
        else
        {
            writer.Write(metadata[..insert]);
        }

        WriteStyleName(writer, name);
        if (style.Data is not null)
            data.CopyTo(styleBlock, style.MetadataOffset - sourceStart);
        writer.Write(styleBlock);
        if (style.Data is null)
            WriteStyleData(writer, data);

        writer.Write(metadata[insert..]);

        return ReplaceMetadata(card, preview, stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    internal static byte[] RemoveStyle(byte[] card, int index)
    {
        int preview = RosterCard.PreviewLength(card);
        var parsed = ReadStyle(card, preview, index, loadAssets: false);
        if (parsed is null || index <= 0 || index >= parsed.Styles.Count)
            throw new InvalidDataException("Could not remove this AA2U style.");

        var original = RosterCard.AauChunk(card.AsSpan(0, preview));
        var metadata = original[TagPrefixBytes..^TagBytes];
        int start = parsed.Styles[index].ContentOffset - DefaultStyleBytes - TagBytes;
        int end = parsed._styleInsertionOffsets[index];
        byte[] remaining = new byte[metadata.Length - (end - start)];
        metadata[..start].CopyTo(remaining);
        metadata[end..].CopyTo(remaining.AsSpan(start));

        return ReplaceMetadata(card, preview, remaining);
    }

    private static void ValidateStyleName(string name, IReadOnlyList<AauStyle> styles)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaximumStyleNameLength)
            throw new InvalidDataException($"Enter a style name with up to {MaximumStyleNameLength} characters.");

        foreach (char character in name)
        {
            // The installed AA2U reader sign-extends the low byte of each UTF-16 character.
            if (char.IsControl(character) || character != unchecked((char)(sbyte)character))
                throw new InvalidDataException("This name uses characters AA2U cannot read back. Use letters, numbers, spaces, or punctuation from ASCII.");
        }
        if (styles.Any(
            style => style.Name == name))
            throw new InvalidDataException("A style with this name already exists.");
    }

    private static void WriteStyleName(BinaryWriter writer, string name)
    {
        Span<byte> field = stackalloc byte[DefaultStyleBytes];
        field.Clear();
        Encoding.Unicode.GetBytes(name, field);
        writer.Write("SSUA"u8);
        writer.Write(field);
    }

    private static void WriteStyleData(BinaryWriter writer, byte[] data)
    {
        writer.Write("SDUA"u8);
        writer.Write(data);
    }

    private static void CopyEyePath(ReadOnlySpan<byte> source, Span<byte> target, byte sourceTerminator, byte targetTerminator)
    {
        int terminatorIndex = source.IndexOf(sourceTerminator);
        int length = terminatorIndex < 0 ? source.Length : terminatorIndex + 1;
        byte mask = (byte)(sourceTerminator ^ targetTerminator);
        for (int index = 0; index < length; index++)
            target[index] = (byte)(source[index] ^ mask);
    }

    internal static byte[] WriteStyles(ReadOnlySpan<byte> originalChunk, IReadOnlyList<AauStyle> styles, Dictionary<int, byte[]> edited)
    {
        byte[] chunk = originalChunk.ToArray();
        foreach (var entry in edited)
        {
            int offset = TagPrefixBytes + styles[entry.Key].MetadataOffset;
            entry.Value.CopyTo(chunk, offset);
        }

        uint checksum = RosterCard.AppearanceChecksum(chunk.AsSpan(TagBytes, chunk.Length - TagBytes * 2));
        var checksumField = chunk.AsSpan(chunk.Length - TagBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(checksumField, checksum);

        return chunk;
    }
}
