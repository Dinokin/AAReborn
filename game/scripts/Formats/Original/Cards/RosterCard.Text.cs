using System.Text;

namespace AAReborn.Formats.Original.Cards;

internal enum CampusCardText
{
    Family,
    Given,
    Description
}

public static partial class RosterCard
{
    private const int ShiftJisCodePage = 932;
    internal const int NativeNameBytes = 260;
    internal const int MaximumWrittenNameBytes = NativeNameBytes - 1;
    private const int FirstPrintableAscii = 0x20;
    private const int AsciiDelete = 0x7f;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    internal static string ReadModuleText(byte[] card, CampusCardText field) => ReadStorageName(card.AsSpan(PreviewLength(card) + TextOffset(field), NativeNameBytes));

    internal static string WriteModuleText(byte[] card, CampusCardText field, string text)
    {
        Span<byte> target = card.AsSpan(PreviewLength(card) + TextOffset(field), NativeNameBytes);
        // The Play structure exposes 260 bytes even for the longer packed Creator description.
        // DEVIATION: original wcstombs_s uses the process locale; now use the card's Shift JIS encoding. Reason: preserve names across Windows and Linux.
        int terminator = text.IndexOf('\0');
        WriteCreatorText(target, terminator < 0 ? text.AsSpan() : text.AsSpan(0, terminator));

        return ReadCreatorText(target);
    }

    private static int TextOffset(CampusCardText field)
    {
        return field switch
        {
            CampusCardText.Family => NativeFamilyNameOffset,
            CampusCardText.Given => NativeGivenNameOffset,
            CampusCardText.Description => NativeDescriptionOffset,
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
    }

    internal static string ReadStorageName(ReadOnlySpan<byte> field)
    {
        Span<byte> name = stackalloc byte[NativeNameBytes];
        var length = 0;

        foreach (byte encoded in field[..NativeNameBytes])
        {
            if (encoded == byte.MaxValue)
                break;

            name[length++] = (byte)(encoded ^ byte.MaxValue);
        }

        return Encoding.Latin1.GetString(name[..length]);
    }

    private static string ReadName(ReadOnlySpan<byte> encodedNameSpan)
    {
        Span<byte> name = stackalloc byte[NativeNameBytes];
        var decodedByteCount = 0;

        foreach (byte encoded in encodedNameSpan[..NativeNameBytes])
        {
            int character = encoded ^ byte.MaxValue;

            if (character == 0)
                break;

            if (character < FirstPrintableAscii || character == AsciiDelete)
                return "";

            name[decodedByteCount++] = (byte)character;
        }

        Span<byte> nameField = name[..decodedByteCount];

        return ShiftJis.GetString(nameField).Trim();
    }

    internal static void ValidateNameLength(string name)
    {
        if (ShiftJis.GetByteCount(name) > MaximumWrittenNameBytes)
            throw new InvalidDataException($"Each name must fit in {MaximumWrittenNameBytes} Shift-JIS bytes.");
    }

    private static string LimitFallbackName(string name)
    {
        if (name.Length <= NativeNameBytes)
            return name;

        var utf16Length = 0;

        foreach (Rune rune in name.EnumerateRunes().Take(NativeNameBytes))
            utf16Length += rune.Utf16SequenceLength;

        return name[..utf16Length];
    }

    private static void WriteCreatorText(Span<byte> target, ReadOnlySpan<char> unicodeText)
    {
        target.Fill(byte.MaxValue);
        // Unicode lives losslessly in the editor document; this is only the legacy runtime adapter.
        var writtenByteCount = 0;

        foreach (Rune rune in unicodeText.EnumerateRunes())
        {
            byte[] bytes = ShiftJis.GetBytes(rune.ToString());

            if (writtenByteCount + bytes.Length >= target.Length)
                break;

            foreach (byte b in bytes)
                target[writtenByteCount++] = (byte)(b ^ byte.MaxValue);
        }
    }

    private static string ReadCreatorText(ReadOnlySpan<byte> bytes)
    {
        int length = bytes.IndexOf(byte.MaxValue);

        if (length < 0)
            length = bytes.Length;

        Span<byte> decoded = length <= CreatorDescriptionBytes ? stackalloc byte[length] : new byte[length];

        for (var index = 0; index < length; index++)
            decoded[index] = (byte)~bytes[index];

        return ShiftJis.GetString(decoded);
    }
}