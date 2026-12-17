using System.Buffers.Binary;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private static readonly byte[] PlanningPreview = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAALSURBVBhXY2AAAgAABQABqtXIUQAAAABJRU5ErkJggg==");

    internal static byte[] CompactPlanningCard(ReadOnlySpan<byte> card, int personality)
    {
        const int nativeSize = V103HeaderSize + NativeLengthBytes;
        var compact = new byte[PlanningPreview.Length + nativeSize];
        PlanningPreview.CopyTo(compact, 0);
        Span<byte> fields = compact.AsSpan(PlanningPreview.Length);
        NativeFields(card)[..V103HeaderSize].CopyTo(fields);

        if ((uint)personality <= byte.MaxValue)
            fields[NativePersonalityOffset] = (byte)personality;

        // Frozen planning only reads the fixed character fields. The full card belongs to the outer class save.
        BinaryPrimitives.WriteUInt32LittleEndian(fields[NativePortraitLengthOffset..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(fields[V103HeaderSize..], nativeSize);

        return compact;
    }
}