namespace AAReborn.Formats.AA2U;

internal static partial class AauModuleFormat
{
    private const int MaximumTreeDepth = 256;
    private const int MinimumModuleBytes = 5 * sizeof(int);
    private const int MinimumTriggerBytes = 4 * sizeof(int);
    private const int MinimumEventBytes = 2 * sizeof(int);
    private const int MinimumActionBytes = 3 * sizeof(int);
    private const int MinimumExpressionBytes = 3 * sizeof(int);
    private const int MinimumVariableBytes = 2 * sizeof(int) + MinimumExpressionBytes;
    private const int MinimumGlobalBytes = 4 * sizeof(int) + sizeof(byte);
    private const int MinimumAtomBytes = 2 * sizeof(int);

    internal static AauModule Read(ReadOnlySpan<byte> bytes)
    {
        using var stream = new MemoryStream(bytes.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);
        try
        {
            return ReadModule(reader);
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("Truncated AA2U module.", error);
        }
    }

    internal static AauModule[] ReadModules(BinaryReader reader)
    {
        return ReadList(reader, MinimumModuleBytes, ReadModule);
    }

    internal static AauTrigger[] ReadTriggers(BinaryReader reader)
    {
        return ReadList(reader, MinimumTriggerBytes, ReadTrigger);
    }

    internal static AauGlobal[] ReadGlobals(BinaryReader reader)
    {
        return ReadList(reader, MinimumGlobalBytes, ReadGlobal);
    }

    internal static Dictionary<string, AauValue> ReadAtoms(BinaryReader reader)
    {
        int count = ReadCount(reader, MinimumAtomBytes);
        var atoms = new Dictionary<string, AauValue>(count, StringComparer.Ordinal);
        for (int index = 0; index < count; index++)
            atoms.TryAdd(ReadText(reader), ReadValue(reader));

        return atoms;
    }

    private static AauModule ReadModule(BinaryReader reader)
    {
        return new(ReadText(reader), ReadText(reader), ReadTriggers(reader), ReadGlobals(reader))
        {
            Dependencies = ReadList(reader, sizeof(int), ReadText)
        };
    }

    private static AauTrigger ReadTrigger(BinaryReader reader)
    {
        return new(ReadText(reader), ReadList(reader, MinimumEventBytes, ReadEvent), ReadList(reader, MinimumVariableBytes, ReadVariable), ReadActions(reader, 0));
    }

    private static AauEvent ReadEvent(BinaryReader reader)
    {
        return new(reader.ReadInt32(), ReadExpressions(reader, 0));
    }

    private static AauAction[] ReadActions(BinaryReader reader, int depth)
    {
        return ReadList(reader, MinimumActionBytes, ReadActionAtDepth);

        AauAction ReadActionAtDepth(BinaryReader input)
        {
            ValidateDepth(depth);

            return new(input.ReadInt32(), ReadExpressions(input, depth), ReadActions(input, depth + 1));
        }
    }

    private static AauExpression[] ReadExpressions(BinaryReader reader, int depth)
    {
        return ReadList(reader, MinimumExpressionBytes, input => ReadExpression(input, depth));
    }

    private static AauExpression ReadExpression(BinaryReader reader, int depth)
    {
        ValidateDepth(depth);
        var type = (AauValueType)reader.ReadInt32();
        int id = reader.ReadInt32();

        return (AauExpressionRecord)id switch
        {
            AauExpressionRecord.Literal => new AauLiteralExpression(type, ReadValue(reader)),
            AauExpressionRecord.Variable => new AauVariableExpression(type, ReadText(reader)),
            AauExpressionRecord.NamedConstant => new AauNamedConstantExpression(type, reader.ReadInt32()),
            _ => new AauCallExpression(type, id, ReadExpressions(reader, depth + 1))
        };
    }

    private static AauGlobal ReadGlobal(BinaryReader reader)
    {
        var global = new AauGlobal((AauValueType)reader.ReadInt32(), ReadText(reader), ReadValue(reader), ReadValue(reader))
        {
            Initialized = ReadFlag(reader)
        };
        // DEVIATION: original retains incompatible scalar types; now rejects mismatched globals outside numeric storage. Reason: strings and Booleans cannot share the numeric payload.
        if (global.Default.Type != AauValueType.Invalid && !AauValue.CanInterpretAs(global.Default.Type, global.Type) ||
            global.Current.Type != AauValueType.Invalid && !AauValue.CanInterpretAs(global.Current.Type, global.Type))
            throw new InvalidDataException($"AA2U global '{global.Name}' has a scalar outside its declared type {global.Type}.");

        return global;
    }

    private static AauVariable ReadVariable(BinaryReader reader)
    {
        return new((AauValueType)reader.ReadInt32(), ReadText(reader), ReadExpression(reader, 0));
    }

    private static AauValue ReadValue(BinaryReader reader)
    {
        return (AauValueType)reader.ReadInt32() switch
        {
            AauValueType.Invalid => default,
            AauValueType.Integer => new(reader.ReadInt32()),
            AauValueType.Boolean => new(ReadFlag(reader)),
            AauValueType.Float => new(reader.ReadSingle()),
            AauValueType.String => new(ReadText(reader)),
            _ => throw new InvalidDataException("Invalid AA2U scalar type.")
        };
    }

    private static bool ReadFlag(BinaryReader reader)
    {
        return reader.ReadByte() switch
        {
            0 => false,
            1 => true,
            _ => throw new InvalidDataException("Invalid AA2U boolean.")
        };
    }

    private static string ReadText(BinaryReader reader)
    {
        int length = ReadCount(reader, sizeof(char));

        return string.Create(length, reader, static (text, input) =>
        {
            for (int index = 0; index < text.Length; index++)
                text[index] = (char)input.ReadUInt16();
        });
    }

    private static T[] ReadList<T>(BinaryReader reader, int minimumItemBytes, Func<BinaryReader, T> read)
    {
        var items = new T[ReadCount(reader, minimumItemBytes)];
        for (int index = 0; index < items.Length; index++)
            items[index] = read(reader);

        return items;
    }

    private static int ReadCount(BinaryReader reader, int minimumItemBytes)
    {
        uint count = reader.ReadUInt32();
        var stream = reader.BaseStream;
        if (count > (stream.Length - stream.Position) / minimumItemBytes)
            throw new InvalidDataException("AA2U record exceeds the remaining input.");

        return (int)count;
    }

    private static void ValidateDepth(int depth)
    {
        if (depth >= MaximumTreeDepth)
            throw new InvalidDataException("AA2U program tree is too deeply nested.");
    }
}
