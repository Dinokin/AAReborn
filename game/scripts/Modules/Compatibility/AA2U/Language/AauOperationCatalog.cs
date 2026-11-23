using AAReborn.Formats.AA2U;

namespace AAReborn.Modules.Compatibility.AA2U.Language;

internal sealed record AauOperationDefinition(string Name, IReadOnlyList<AauValueType> Parameters, AauValueType ResultType = AauValueType.Invalid);

internal static partial class AauOperationCatalog
{
    private readonly record struct AauNamedConstant(int Id, AauValue Value);

    internal static AauOperationDefinition? Action(int id)
    {
        return ByOrdinal(Actions, id);
    }

    internal static AauOperationDefinition? Event(int id)
    {
        return ByOrdinal(Events, id);
    }

    internal static AauOperationDefinition? Expression(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Invalid => ByOrdinal(InvalidExpressions, id),
            AauValueType.Integer => ByOrdinal(IntegerExpressions, id),
            AauValueType.Boolean => ByOrdinal(BooleanExpressions, id),
            AauValueType.Float => ByOrdinal(FloatExpressions, id),
            AauValueType.String => ByOrdinal(StringExpressions, id),
            _ => null
        };
    }

    internal static AauValue? NamedConstant(AauValueType type, int id)
    {
        if (type != AauValueType.Integer)
            return null;

        foreach (var constant in IntegerNamedConstants)
        {
            if (constant.Id == id)
                return constant.Value;
        }

        if (id < 1 || id > IntegerNamedConstants.Length)
            return null;

        return IntegerNamedConstants[id - 1].Value;
    }

    private static AauOperationDefinition? ByOrdinal(AauOperationDefinition[] entries, int id)
    {
        if (id < 1 || id > entries.Length)
            return null;

        return entries[id - 1];
    }
}
