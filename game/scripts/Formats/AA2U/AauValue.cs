namespace AAReborn.Formats.AA2U;

internal enum AauValueKind
{
    Invalid = 0,
    Integer = 1,
    Boolean = 2,
    Float = 3,
    String = 4
}

internal readonly record struct AauValue
{
    private readonly string? _string;

    internal AauValue(int integer)
    {
        Type = AauValueKind.Integer;
        Integer = integer;
    }

    internal AauValue(bool boolean)
    {
        Type = AauValueKind.Boolean;
        // DEVIATION: the original writes only the low bool byte; clear its unused upper bytes for deterministic numeric alias reads.
        Integer = boolean ? 1 : 0;
    }

    internal AauValue(float number)
    {
        Type = AauValueKind.Float;
        Integer = BitConverter.SingleToInt32Bits(number);
    }

    internal AauValue(string text)
    {
        Type = AauValueKind.String;
        _string = text;
    }

    internal AauValueKind Type { get; }
    internal int Integer { get; }

    internal bool Boolean => (byte)Integer != 0;
    internal float Float => BitConverter.Int32BitsToSingle(Integer);
    internal string String => _string ?? "";

    internal static bool IsNumeric(AauValueKind type) => type is AauValueKind.Integer or AauValueKind.Boolean or AauValueKind.Float;
}