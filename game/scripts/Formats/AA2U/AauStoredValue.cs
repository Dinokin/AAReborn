namespace AAReborn.Formats.AA2U;

internal readonly record struct AauStoredValue
{
    internal AauStoredValue(AauValue scalar) => Scalar = scalar;

    internal AauStoredValue(IReadOnlyList<AauStoredValue> list) => List = list;

    internal AauStoredValue(IReadOnlyDictionary<string, AauStoredValue> table) => Table = table;

    internal AauValue Scalar { get; }
    internal IReadOnlyList<AauStoredValue>? List { get; }
    internal IReadOnlyDictionary<string, AauStoredValue>? Table { get; }
    internal AauValueKind Type => Scalar.Type;
    internal int Integer => Scalar.Integer;
    internal bool Boolean => Scalar.Boolean;
    internal float Float => Scalar.Float;
    internal string String => Scalar.String;

    internal AauStoredValue Field(string key) => Table?.GetValueOrDefault(key) ?? default;

    public static implicit operator AauStoredValue(AauValue scalar) => new(scalar);
}