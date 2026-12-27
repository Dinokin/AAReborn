using System.Buffers.Binary;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    internal static readonly byte[] CompactPreview = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAALSURBVBhXY2AAAgAABQABqtXIUQAAAABJRU5ErkJggg==");

    internal static byte[] CompactCard(ReadOnlySpan<byte> card, int personality)
    {
        const int nativeSize = V103HeaderSize + NativeLengthBytes;
        var compact = new byte[CompactPreview.Length + nativeSize];
        CompactPreview.CopyTo(compact, 0);
        Span<byte> fields = compact.AsSpan(CompactPreview.Length);
        NativeFields(card)[..V103HeaderSize].CopyTo(fields);

        if ((uint)personality <= byte.MaxValue)
            fields[OriginalCardFields.PersonalityField] = (byte)personality;

        // Style projection and frozen planning only need the fixed character fields.
        BinaryPrimitives.WriteUInt32LittleEndian(fields[NativePortraitLengthOffset..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(fields[V103HeaderSize..], nativeSize);

        return compact;
    }
}