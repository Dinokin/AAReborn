using AAReborn.Characters.Personalities;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int CreatorItemCount = 3;
    private const int CreatorItemStart = 0x74b;
    private const int CompleteCreatorItemsEnd = CreatorItemStart + CreatorItemCount * NativeNameBytes;

    internal static string ReadCreatorItem(ReadOnlySpan<byte> card, CreatorItem item) => ReadCreatorText(NativeFields(card).Slice(CreatorItemOffset(item), NativeNameBytes));

    internal static string ReadCreatorItemStorageName(ReadOnlySpan<byte> card, CreatorItem item) => ReadStorageName(card.Slice(PreviewLength(card) + CreatorItemOffset(item), NativeNameBytes));

    internal static byte[] WithCreatorItemStorageName(byte[] card, CreatorItem item, string storageName)
    {
        var updated = (byte[])card.Clone();
        Span<byte> field = CreatorItemField(updated, item);
        // DEVIATION: original copies without checking the field length; now bounds the copy to the item field.
        // The script replaces the bytes through the first NUL and preserves the remaining field.
        var length = 0;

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
        Span<byte> firstField = CreatorItemField(first, item);
        Span<byte> secondField = CreatorItemField(second, item);
        byte[] previousFirst = firstField.ToArray();
        secondField.CopyTo(firstField);
        previousFirst.CopyTo(secondField);
    }

    private static Span<byte> CreatorItemField(Span<byte> card, CreatorItem item) => card.Slice(PreviewLength(card) + CreatorItemOffset(item), NativeNameBytes);

    private static int CreatorItemOffset(CreatorItem item)
    {
        if (!Enum.IsDefined(item))
            throw new ArgumentOutOfRangeException(nameof(item));

        return CreatorItemStart + (int)item * NativeNameBytes;
    }

    internal static string ReadRecordItem(byte[]? card, CreatorItem item)
    {
        if (card is null)
            return "";

        ReadOnlySpan<byte> fields = NativeFields(card);

        return fields.Length >= CompleteCreatorItemsEnd ? ReadCreatorText(fields.Slice(CreatorItemOffset(item), NativeNameBytes)).Trim() : "";
    }
}