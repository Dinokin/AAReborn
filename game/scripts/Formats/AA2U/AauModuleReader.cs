namespace AAReborn.Formats.AA2U;

internal sealed class AauModuleReader(BinaryReader reader)
{
    // DEVIATION: original used file counts and nesting directly; now both are bounded before decoding. Reason: bound allocations and recursion for imported cards and loose files.
    private const int MaximumRows = 65536;
    private const int MaximumDepth = 128;
    private const int MinimumActionBytes = 3 * sizeof(int);
    private const int MinimumEventBytes = 2 * sizeof(int);
    private const int MinimumExpressionBytes = 3 * sizeof(int);
    private const int MinimumVariableBytes = 2 * sizeof(int) + MinimumExpressionBytes;
    private const int MinimumGlobalBytes = 4 * sizeof(int) + sizeof(bool);
    private const int MinimumTriggerBytes = 4 * sizeof(int);
    private const int MinimumModuleBytes = 5 * sizeof(int);
    private const int MinimumStorageEntryBytes = 2 * sizeof(int);

    internal static AauModule ReadLoose(ReadOnlySpan<byte> bytes)
    {
        using var binary = new BinaryReader(new MemoryStream(bytes.ToArray(), writable: false));
        try
        {
            return new AauModuleReader(binary).ReadModule();
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("Truncated AA2Unlimited module.", error);
        }
    }

    internal IReadOnlyList<AauModule> ReadModules()
    {
        return ReadVector(ReadModule, MinimumModuleBytes);
    }

    internal IReadOnlyList<AauGlobal> ReadGlobals()
    {
        return ReadVector(ReadGlobal, MinimumGlobalBytes);
    }

    internal void SkipStandaloneTriggers()
    {
        int count = ReadCount(MinimumTriggerBytes, MaximumRows);
        for (int index = 0; index < count; index++)
            ReadTrigger();
    }

    internal IReadOnlyDictionary<string, AauValue> ReadCardStorage()
    {
        int count = ReadCount(MinimumStorageEntryBytes, MaximumRows);
        var storage = new Dictionary<string, AauValue>(count, StringComparer.Ordinal);
        for (int index = 0; index < count; index++)
            storage.TryAdd(ReadText(), ReadValue());

        return storage;
    }

    private AauModule ReadModule()
    {
        var module = new AauModule(ReadText(), ReadText(), ReadVector(ReadTrigger, MinimumTriggerBytes), ReadGlobals())
        {
            Dependencies = ReadVector(ReadText, sizeof(int))
        };

        return module;
    }

    private AauTrigger ReadTrigger()
    {
        return new(ReadText(), ReadVector(ReadEvent, MinimumEventBytes), ReadVector(ReadVariable, MinimumVariableBytes), ReadActions(0));
    }

    private AauEventBinding ReadEvent()
    {
        return new(reader.ReadInt32(), ReadExpressions(0));
    }

    private AauGlobal ReadGlobal()
    {
        return new(ReadKind(), ReadText(), ReadValue(), ReadValue())
        {
            Initialized = reader.ReadBoolean()
        };
    }

    private AauVariable ReadVariable()
    {
        return new(ReadKind(), ReadText(), ReadExpression(0));
    }

    private AauAction[] ReadActions(int depth)
    {
        return ReadVector(() => ReadAction(depth), MinimumActionBytes);
    }

    private AauAction ReadAction(int depth)
    {
        CheckDepth(depth);

        return new(reader.ReadInt32(), ReadExpressions(0), ReadActions(depth + 1));
    }

    private AauExpression[] ReadExpressions(int depth)
    {
        return ReadVector(() => ReadExpression(depth), MinimumExpressionBytes);
    }

    private AauExpression ReadExpression(int depth)
    {
        CheckDepth(depth);

        AauValueKind type = ReadKind();
        int id = reader.ReadInt32();

        return (AauStructuralExpression)id switch
        {
            AauStructuralExpression.Constant => new(type, id) { Constant = ReadValue() },
            AauStructuralExpression.Variable => new(type, id) { Variable = ReadText() },
            AauStructuralExpression.NamedConstant => new(type, id) { Selector = reader.ReadInt32() },
            _ => new(type, id) { Parameters = ReadExpressions(depth + 1) }
        };
    }

    private AauValue ReadValue()
    {
        return ReadKind() switch
        {
            AauValueKind.Invalid => default,
            AauValueKind.Integer => new(reader.ReadInt32()),
            AauValueKind.Boolean => new(reader.ReadBoolean()),
            AauValueKind.Float => new(reader.ReadSingle()),
            AauValueKind.String => new(ReadText()),
            _ => throw new InvalidDataException("Unknown AA2Unlimited value type.")
        };
    }

    private AauValueKind ReadKind()
    {
        var kind = (AauValueKind)reader.ReadInt32();

        return kind >= AauValueKind.Invalid && kind <= AauValueKind.String ? kind : throw new InvalidDataException("Unknown AA2Unlimited value type.");
    }

    private string ReadText()
    {
        int length = ReadCount(sizeof(char), int.MaxValue);

        return string.Create(length, reader, static (text, input) =>
        {
            for (int index = 0; index < text.Length; index++)
                text[index] = (char)input.ReadUInt16();
        });
    }

    private T[] ReadVector<T>(Func<T> read, int minimumBytes)
    {
        int count = ReadCount(minimumBytes, MaximumRows);
        if (count == 0)
            return [];

        var entries = new T[count];
        for (int index = 0; index < count; index++)
            entries[index] = read();

        return entries;
    }

    private int ReadCount(int minimumBytes, int maximum)
    {
        uint count = reader.ReadUInt32();
        long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
        if (count > maximum || count > remaining / minimumBytes)
            throw new InvalidDataException("Invalid AA2Unlimited module record count.");

        return (int)count;
    }

    private static void CheckDepth(int depth)
    {
        if (depth >= MaximumDepth)
            throw new InvalidDataException("AA2Unlimited module nesting is too deep.");
    }
}
