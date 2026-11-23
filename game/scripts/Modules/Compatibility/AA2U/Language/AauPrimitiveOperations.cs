using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using AAReborn.Formats.AA2U;

namespace AAReborn.Modules.Compatibility.AA2U.Language;

internal static partial class AauPrimitiveOperations
{
    // UCRT recognizes decimal digits from these UTF-16 blocks.
    private const string DecimalZeros = "0\u0660\u06F0\u0966\u09E6\u0A66\u0AE6\u0B66\u0C66\u0CE6\u0D66\u0E50\u0ED0\u0F20\u1040\u17E0\u1810\uFF10";
    private const int DecimalRadix = 10;
    private const int FloatTextPrecision = 6;
    private const int HexDigitBits = 4;
    private const int DoubleSignificandBits = 53;

    private enum IntegerOperation
    {
        Add = 5,
        Subtract = 6,
        Divide = 7,
        Multiply = 8,
        FromFloat = 23,
        StringLength = 42,
        FirstIndexOf = 43,
        FromString = 44,
        FirstIndexOfFrom = 45
    }

    private enum BooleanOperation
    {
        IntegerGreaterThan = 6,
        IntegerGreaterThanOrEqual = 7,
        IntegerEqual = 8,
        IntegerLessThanOrEqual = 9,
        IntegerLessThan = 10,
        Not = 11,
        StringEqual = 12,
        IntegerNotEqual = 13,
        FloatGreaterThan = 18,
        FloatGreaterThanOrEqual = 19,
        FloatEqual = 20,
        FloatLessThanOrEqual = 21,
        FloatLessThan = 22,
        FloatNotEqual = 23
    }

    private enum FloatOperation
    {
        Add = 5,
        Subtract = 6,
        Divide = 7,
        Multiply = 8,
        FromInteger = 9,
        FromString = 11
    }

    private enum StringOperation
    {
        Substring = 4,
        Concatenate = 8,
        FromInteger = 9,
        FromFloat = 10,
        FromBoolean = 11,
        AddLuaParameter = 21,
        CsvField = 24
    }

    internal static bool AppendsLuaParameter(AauCallExpression call)
    {
        return call.Type == AauValueType.String && (StringOperation)call.Id == StringOperation.AddLuaParameter;
    }

    internal static bool Supports(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Integer => Enum.IsDefined((IntegerOperation)id),
            AauValueType.Boolean => Enum.IsDefined((BooleanOperation)id),
            AauValueType.Float => Enum.IsDefined((FloatOperation)id),
            AauValueType.String => Enum.IsDefined((StringOperation)id),
            _ => false
        };
    }

    internal static AauValue Evaluate(AauValueType type, int id, AauValue[] args)
    {
        return type switch
        {
            AauValueType.Integer => EvaluateInteger((IntegerOperation)id, args),
            AauValueType.Boolean => EvaluateBoolean((BooleanOperation)id, args),
            AauValueType.Float => EvaluateFloat((FloatOperation)id, args),
            AauValueType.String => EvaluateString((StringOperation)id, args),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported AA2U expression type.")
        };
    }

    private static AauValue EvaluateInteger(IntegerOperation operation, AauValue[] args)
    {
        return operation switch
        {
            IntegerOperation.Add => new(unchecked(args[0].Integer + args[1].Integer)),
            IntegerOperation.Subtract => new(unchecked(args[0].Integer - args[1].Integer)),
            IntegerOperation.Divide => new(args[0].Integer / args[1].Integer),
            IntegerOperation.Multiply => new(unchecked(args[0].Integer * args[1].Integer)),
            IntegerOperation.FromFloat => new(FloatToInteger(args[0].Float)),
            IntegerOperation.StringLength => new(args[0].String.Length),
            IntegerOperation.FirstIndexOf => new(FirstIndexOf(args[0].String, args[1].String, 0)),
            IntegerOperation.FromString => new(ParseInteger(args[0].String)),
            IntegerOperation.FirstIndexOfFrom => new(FirstIndexOf(args[0].String, args[1].String, args[2].Integer)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unsupported AA2U integer expression.")
        };
    }

    private static AauValue EvaluateBoolean(BooleanOperation operation, AauValue[] args)
    {
        return operation switch
        {
            BooleanOperation.IntegerGreaterThan => new(args[0].Integer > args[1].Integer),
            BooleanOperation.IntegerGreaterThanOrEqual => new(args[0].Integer >= args[1].Integer),
            BooleanOperation.IntegerEqual => new(args[0].Integer == args[1].Integer),
            BooleanOperation.IntegerLessThanOrEqual => new(args[0].Integer <= args[1].Integer),
            BooleanOperation.IntegerLessThan => new(args[0].Integer < args[1].Integer),
            BooleanOperation.Not => new(!args[0].Boolean),
            BooleanOperation.StringEqual => new(string.Equals(args[0].String, args[1].String, StringComparison.Ordinal)),
            BooleanOperation.IntegerNotEqual => new(args[0].Integer != args[1].Integer),
            BooleanOperation.FloatGreaterThan => new(args[0].Float > args[1].Float),
            BooleanOperation.FloatGreaterThanOrEqual => new(args[0].Float >= args[1].Float),
            BooleanOperation.FloatEqual => new(args[0].Float == args[1].Float),
            BooleanOperation.FloatLessThanOrEqual => new(args[0].Float <= args[1].Float),
            BooleanOperation.FloatLessThan => new(args[0].Float < args[1].Float),
            BooleanOperation.FloatNotEqual => new(args[0].Float != args[1].Float),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unsupported AA2U boolean expression.")
        };
    }

    private static AauValue EvaluateFloat(FloatOperation operation, AauValue[] args)
    {
        return operation switch
        {
            FloatOperation.Add => new(args[0].Float + args[1].Float),
            FloatOperation.Subtract => new(args[0].Float - args[1].Float),
            FloatOperation.Divide => new(args[0].Float / args[1].Float),
            FloatOperation.Multiply => new(args[0].Float * args[1].Float),
            FloatOperation.FromInteger => new((float)args[0].Integer),
            FloatOperation.FromString => new(ParseFloat(args[0].String)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unsupported AA2U float expression.")
        };
    }

    private static AauValue EvaluateString(StringOperation operation, AauValue[] args)
    {
        return operation switch
        {
            StringOperation.Substring => new(Substring(args[0].String, args[1].Integer, args[2].Integer)),
            StringOperation.Concatenate => new(args[0].String + args[1].String),
            StringOperation.FromInteger => new(args[0].Integer.ToString(CultureInfo.InvariantCulture)),
            StringOperation.FromFloat => new(FormatFloat(args[0].Float)),
            StringOperation.FromBoolean => new(args[0].Boolean ? "1" : "0"),
            StringOperation.AddLuaParameter => new(args[0].String + "\n" + args[1].String),
            StringOperation.CsvField => new(GetCsvField(args[0].String, args[1].Integer, args[2].String)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unsupported AA2U string expression.")
        };
    }

    private static int FloatToInteger(float number)
    {
        // The Win32 SSE2 truncating conversion yields INT_MIN for an invalid operand.
        if (number >= int.MinValue && (double)number <= int.MaxValue)
            return (int)number;

        return int.MinValue;
    }

    private static int FirstIndexOf(string source, string needle, int start)
    {
        if ((uint)start > (uint)source.Length)
            return -1;

        // std::wstring::find reads the needle as a NUL-terminated wide string.
        int terminator = needle.IndexOf('\0');
        if (terminator >= 0)
            needle = needle[..terminator];

        return source.IndexOf(needle, start, StringComparison.Ordinal);
    }

    private static int ParseInteger(string text)
    {
        ReadOnlySpan<char> remaining = text.AsSpan().TrimStart();
        if (remaining.IsEmpty)
            return 0;

        bool negative = remaining[0] == '-';
        if (remaining[0] is '+' or '-')
            remaining = remaining[1..];

        long magnitude = 0;
        long limit = negative ? -(long)int.MinValue : int.MaxValue;
        foreach (char character in remaining)
        {
            int digit = DecimalDigit(character);
            if (digit < 0)
                break;

            magnitude = magnitude * DecimalRadix + digit;
            if (magnitude > limit)
                return negative ? int.MinValue : int.MaxValue;
        }

        return (int)(negative ? -magnitude : magnitude);
    }

    private static int DecimalDigit(char character)
    {
        foreach (char zero in DecimalZeros)
        {
            int digit = character - zero;
            if ((uint)digit < DecimalRadix)
                return digit;
        }

        return -1;
    }

    [GeneratedRegex(@"^[+-]?(?:(?<special>inf|nan)|0x(?<whole>[0-9a-f]*)(?:\.(?<fraction>[0-9a-f]*))?(?:p(?<power>[+-]?[0-9]+))?|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:e[+-]?[0-9]+)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FloatingPrefix();

    private static float ParseFloat(string text)
    {
        // DEVIATION: AA2U checks ambient CRT errno after _wtof; AAReborn converts the supplied text alone. Reason: the portable trigger VM has no shared CRT error state.
        string input = text.TrimStart();
        string normalized = string.Create(input.Length, input, NormalizeWideDigits);
        var match = FloatingPrefix().Match(normalized);
        if (!match.Success)
            return 0;

        bool negative = normalized[0] == '-';
        if (match.Groups["special"] is { Success: true } special)
        {
            float magnitude = special.ValueSpan.Equals("inf", StringComparison.OrdinalIgnoreCase) ? float.PositiveInfinity : float.NaN;

            return MathF.CopySign(magnitude, negative ? -1 : 1);
        }

        if (match.Groups["whole"].Success)
            return ParseHexFloat(match, negative);

        return (float)double.Parse(match.ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static void NormalizeWideDigits(Span<char> normalized, string input)
    {
        for (int index = 0; index < input.Length; index++)
        {
            char character = input[index];
            int digit = character > 127 ? DecimalDigit(character) : -1;
            normalized[index] = digit < 0 ? character : (char)('0' + digit);
        }
    }

    private static float ParseHexFloat(Match match, bool negative)
    {
        string fraction = match.Groups["fraction"].Value;
        var significand = BigInteger.Parse("0" + match.Groups["whole"].Value + fraction, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        if (significand.IsZero)
            return negative ? -0f : 0f;

        int shift = (int)Math.Max(0, significand.GetBitLength() - DoubleSignificandBits);
        if (shift > 0)
        {
            // _wtof rounds to a double before AA2U converts it to a single.
            var rounded = significand >> shift;
            var remainder = significand - (rounded << shift);
            var halfway = BigInteger.One << (shift - 1);
            significand = remainder > halfway || remainder == halfway && !rounded.IsEven ? rounded + 1 : rounded;
        }

        var power = match.Groups["power"];
        int exponent = 0;
        if (power.Success && !int.TryParse(power.ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent))
            exponent = power.ValueSpan[0] == '-' ? int.MinValue : int.MaxValue;

        long binaryScale = (long)exponent - (long)fraction.Length * HexDigitBits + shift;
        float magnitude = (float)Math.ScaleB((double)significand, (int)Math.Clamp(binaryScale, int.MinValue, int.MaxValue));

        return negative ? -magnitude : magnitude;
    }

    private static string Substring(string source, int start, int length)
    {
        // AA2U subtracts the negative index from the length before calling substr.
        if (start < 0)
            start = unchecked(source.Length - start);

        if ((uint)start > (uint)source.Length)
            throw new InvalidDataException("AA2U substring starts outside the input string.");

        return source.Substring(start, Math.Min(Math.Max(length, 0), source.Length - start));
    }

    private static string FormatFloat(float number)
    {
        // The v140 CRT rounds %f midpoint digits away from zero.
        if (float.IsFinite(number))
            return Math.Round((double)number, FloatTextPrecision, MidpointRounding.AwayFromZero).ToString("F6", CultureInfo.InvariantCulture);

        if (float.IsInfinity(number))
            return float.IsNegative(number) ? "-inf" : "inf";

        if (BitConverter.SingleToInt32Bits(number) == BitConverter.SingleToInt32Bits(float.NaN))
            return "-nan(ind)";

        return float.IsNegative(number) ? "-nan" : "nan";
    }

    private static string GetCsvField(string text, int index, string separator)
    {
        // DEVIATION: original loops with an empty separator; now reports invalid data. Reason: the split never advances.
        if (separator.Length == 0)
            throw new InvalidDataException("An AA2U CSV separator cannot be empty.");

        string[] fields = text.Split(separator, StringSplitOptions.None);

        // The signed index is converted to Win32 size_t before the remainder.
        return fields[unchecked((uint)index) % (uint)fields.Length];
    }
}
