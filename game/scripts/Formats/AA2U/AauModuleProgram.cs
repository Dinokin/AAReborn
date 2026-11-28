namespace AAReborn.Formats.AA2U;

internal enum AauValueKind
{
    Invalid = 0,
    Integer = 1,
    Boolean = 2,
    Float = 3,
    String = 4
}

internal enum AauStructuralExpression
{
    Constant = 1,
    Variable = 2,
    NamedConstant = 3
}

internal readonly record struct AauValue
{
    private readonly string? _string;
    private readonly int _numericBits;

    internal AauValue(int integer)
    {
        Type = AauValueKind.Integer;
        _numericBits = integer;
    }

    internal AauValue(bool boolean)
    {
        Type = AauValueKind.Boolean;
        // DEVIATION: the original writes only the low bool byte; clear its unused upper bytes for deterministic numeric alias reads.
        _numericBits = boolean ? 1 : 0;
    }

    internal AauValue(float number)
    {
        Type = AauValueKind.Float;
        _numericBits = BitConverter.SingleToInt32Bits(number);
    }

    internal AauValue(string text)
    {
        Type = AauValueKind.String;
        _string = text;
    }

    internal static bool IsNumeric(AauValueKind type)
    {
        return type is AauValueKind.Integer or AauValueKind.Boolean or AauValueKind.Float;
    }

    internal AauValueKind Type { get; }
    internal int Integer => _numericBits;
    internal bool Boolean => (byte)_numericBits != 0;
    internal float Float => BitConverter.Int32BitsToSingle(_numericBits);
    internal string String => _string ?? "";
}

internal sealed record AauExpression(AauValueKind Type, int Id)
{
    internal IReadOnlyList<AauExpression> Parameters { get; init; } = [];
    internal AauValue Constant { get; init; }
    internal string Variable { get; init; } = "";
    internal int Selector { get; init; }
}

internal sealed record AauAction(int Id, IReadOnlyList<AauExpression> Parameters, IReadOnlyList<AauAction> Children);

internal sealed record AauEventBinding(int Id, IReadOnlyList<AauExpression> Parameters);

internal sealed record AauVariable(AauValueKind Type, string Name, AauExpression Default);

internal sealed record AauGlobal(AauValueKind Type, string Name, AauValue Default, AauValue Current)
{
    internal bool Initialized { get; init; }
    internal AauValue InitialValue => Current.Type is AauValueKind.Invalid ? Default : Current;
}

internal sealed record AauTrigger(string Name, IReadOnlyList<AauEventBinding> Events, IReadOnlyList<AauVariable> Locals, IReadOnlyList<AauAction> Actions);

internal sealed record AauModule(string Name, string Description, IReadOnlyList<AauTrigger> Triggers, IReadOnlyList<AauGlobal> Globals)
{
    internal IReadOnlyList<string> Dependencies { get; init; } = [];
}

internal sealed record AauModuleCardData(IReadOnlyList<AauModule> Modules, IReadOnlyList<AauGlobal> Globals, IReadOnlyDictionary<string, AauValue> CardStorage)
{
    internal static AauModuleCardData Empty { get; } = new([], [], new Dictionary<string, AauValue>());
}
