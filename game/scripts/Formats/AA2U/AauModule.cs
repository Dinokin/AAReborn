namespace AAReborn.Formats.AA2U;

internal enum AauValueType
{
    Invalid = 0,
    Integer = 1,
    Boolean = 2,
    Float = 3,
    String = 4
}

internal enum AauExpressionRecord
{
    Literal = 1,
    Variable = 2,
    NamedConstant = 3
}

internal readonly record struct AauValue(AauValueType Type, object? Literal)
{
    internal AauValue(int integer) : this(AauValueType.Integer, integer) { }
    internal AauValue(bool boolean) : this(AauValueType.Boolean, boolean) { }
    internal AauValue(float number) : this(AauValueType.Float, number) { }
    internal AauValue(string text) : this(AauValueType.String, text) { }

    internal int Integer => (int)Literal!;
    internal bool Boolean => (bool)Literal!;
    internal float Float => (float)Literal!;
    internal string String => (string)Literal!;

    internal static bool CanInterpretAs(AauValueType stored, AauValueType expected)
    {
        return stored == expected ||
            (stored is AauValueType.Integer or AauValueType.Float) && (expected is AauValueType.Integer or AauValueType.Float);
    }
}

internal abstract record AauExpression(AauValueType Type, int Id);

internal sealed record AauLiteralExpression(AauValueType Type, AauValue Constant)
    : AauExpression(Type, (int)AauExpressionRecord.Literal);

internal sealed record AauVariableExpression(AauValueType Type, string Name)
    : AauExpression(Type, (int)AauExpressionRecord.Variable);

internal sealed record AauNamedConstantExpression(AauValueType Type, int ConstantId)
    : AauExpression(Type, (int)AauExpressionRecord.NamedConstant);

internal sealed record AauCallExpression(AauValueType Type, int Id, IReadOnlyList<AauExpression> Parameters)
    : AauExpression(Type, Id);

internal sealed record AauEvent(int Id, IReadOnlyList<AauExpression> Parameters);

internal sealed record AauAction(int Id, IReadOnlyList<AauExpression> Parameters, IReadOnlyList<AauAction> Children);

internal sealed record AauVariable(AauValueType Type, string Name, AauExpression Default);

internal sealed record AauGlobal(AauValueType Type, string Name, AauValue Default, AauValue Current)
{
    internal bool Initialized
    {
        get; init;
    }
}

internal sealed record AauTrigger(
    string Name,
    IReadOnlyList<AauEvent> Events,
    IReadOnlyList<AauVariable> Locals,
    IReadOnlyList<AauAction> Actions);

internal sealed record AauModule(
    string Name,
    string Description,
    IReadOnlyList<AauTrigger> Triggers,
    IReadOnlyList<AauGlobal> Globals)
{
    internal IReadOnlyList<string> Dependencies { get; init; } = [];
}
