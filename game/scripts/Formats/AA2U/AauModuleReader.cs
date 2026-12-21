namespace AAReborn.Formats.AA2U;

internal sealed class AauModuleReader(BinaryReader reader, bool discardPrograms = false)
{
    // DEVIATION: original used file counts and nesting directly; now both are bounded before decoding. Reason: bound allocations and recursion for imported cards and loose files.
    private const int MaximumDepth = 128;
    private const int MinimumActionBytes = 3 * sizeof(int);
    private const int MinimumEventBytes = 2 * sizeof(int);
    private const int MinimumExpressionBytes = 3 * sizeof(int);
    private const int MinimumVariableBytes = 2 * sizeof(int) + MinimumExpressionBytes;
    private const int MinimumGlobalBytes = 4 * sizeof(int) + sizeof(bool);
    private const int MinimumTriggerBytes = 4 * sizeof(int);
    private const int MinimumModuleBytes = 5 * sizeof(int);
    private const int MinimumStorageEntryBytes = 2 * sizeof(int);

    internal bool DiscardPrograms { get; private set; } = discardPrograms;

    internal static AauModule ReadLoose(Stream stream, long length)
    {
        using var input = new BoundedModuleStream(stream, length);
        using var binary = new BinaryReader(input);
        Span<byte> trailing = stackalloc byte[1024];

        try
        {
            return ReadLooseModule(binary);
        }
        finally
        {
            while (stream.Position < length)
                stream.ReadExactly(trailing[..(int)Math.Min(trailing.Length, length - stream.Position)]);
        }
    }

    private static AauModule ReadLooseModule(BinaryReader reader)
    {
        try
        {
            return new AauModuleReader(reader).ReadModule();
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("Truncated AA2Unlimited module.", error);
        }
    }

    internal IReadOnlyList<AauModule> ReadModules() => ReadVector(ReadModule, MinimumModuleBytes);

    internal IReadOnlyList<AauGlobal> ReadGlobals() => ReadVector(ReadGlobal, MinimumGlobalBytes);

    internal void SkipStandaloneTriggers()
    {
        bool previous = DiscardPrograms;
        DiscardPrograms = true;

        try
        {
            ReadVector(ReadTrigger, MinimumTriggerBytes);
        }
        finally
        {
            DiscardPrograms = previous;
        }
    }

    internal IReadOnlyDictionary<string, AauValue> ReadCardStorage()
    {
        int count = ReadCount(MinimumStorageEntryBytes);
        Dictionary<string, AauValue>? storage = DiscardPrograms ? null : new Dictionary<string, AauValue>(count, StringComparer.Ordinal);

        for (var index = 0; index < count; index++)
        {
            string key = ReadText();
            AauValue entry = ReadValue();
            storage?.TryAdd(key, entry);
        }

        return storage ?? AauModuleCardData.Empty.CardStorage;
    }

    private AauModule ReadModule()
    {
        string name = ReadText();
        string description = ReadText();
        AauTrigger[] triggers = ReadVector(ReadTrigger, MinimumTriggerBytes);
        IReadOnlyList<AauGlobal> globals = ReadGlobals();
        string[] dependencies = ReadVector(ReadText, sizeof(int));

        return DiscardPrograms
            ? null!
            : new AauModule(name, description, triggers, globals)
            {
                Dependencies = dependencies
            };
    }

    private AauTrigger ReadTrigger()
    {
        string name = ReadText();
        AauEventBinding[] events = ReadVector(ReadEvent, MinimumEventBytes);
        AauVariable[] locals = ReadVector(ReadVariable, MinimumVariableBytes);
        AauAction[] actions = ReadActions(0);

        return DiscardPrograms ? null! : new AauTrigger(name, events, locals, actions);
    }

    private AauEventBinding ReadEvent()
    {
        int id = reader.ReadInt32();
        AauExpression[] parameters = ReadExpressions(0);

        return DiscardPrograms ? null! : new AauEventBinding(id, parameters);
    }

    private AauGlobal ReadGlobal()
    {
        AauValueKind type = ReadKind();
        string name = ReadText();
        AauValue initial = ReadValue();
        AauValue current = ReadValue();
        bool initialized = reader.ReadBoolean();

        return DiscardPrograms
            ? null!
            : new AauGlobal(type, name, initial, current)
            {
                Initialized = initialized
            };
    }

    private AauVariable ReadVariable()
    {
        AauValueKind type = ReadKind();
        string name = ReadText();
        AauExpression initial = ReadExpression(0);

        return DiscardPrograms ? null! : new AauVariable(type, name, initial);
    }

    private AauAction[] ReadActions(int depth)
    {
        return ReadVector(() => ReadAction(depth), MinimumActionBytes);
    }

    private AauAction ReadAction(int depth)
    {
        CheckDepth(depth);

        int id = reader.ReadInt32();
        AauExpression[] parameters = ReadExpressions(0);
        AauAction[] children = ReadActions(depth + 1);

        return DiscardPrograms ? null! : new AauAction(id, parameters, children);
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

        switch ((AauStructuralExpression)id)
        {
            case AauStructuralExpression.Constant:
                AauValue constant = ReadValue();

                return DiscardPrograms
                    ? null!
                    : new AauExpression(type, id)
                    {
                        Constant = constant
                    };
            case AauStructuralExpression.Variable:
                string name = ReadText();

                return DiscardPrograms
                    ? null!
                    : new AauExpression(type, id)
                    {
                        Variable = name
                    };
            case AauStructuralExpression.NamedConstant:
                int selector = reader.ReadInt32();

                return DiscardPrograms
                    ? null!
                    : new AauExpression(type, id)
                    {
                        Selector = selector
                    };
            default:
                AauExpression[] parameters = ReadExpressions(depth + 1);

                return DiscardPrograms
                    ? null!
                    : new AauExpression(type, id)
                    {
                        Parameters = parameters
                    };
        }
    }

    private AauValue ReadValue()
    {
        return ReadKind() switch
        {
            AauValueKind.Invalid => default,
            AauValueKind.Integer => new AauValue(reader.ReadInt32()),
            AauValueKind.Boolean => new AauValue(reader.ReadBoolean()),
            AauValueKind.Float => new AauValue(reader.ReadSingle()),
            AauValueKind.String => new AauValue(ReadText()),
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
        int length = ReadCount(sizeof(char));

        if (DiscardPrograms)
        {
            reader.BaseStream.Position += (long)length * sizeof(char);

            return "";
        }

        return string.Create(length, reader, static (text, input) =>
        {
            for (var index = 0; index < text.Length; index++)
                text[index] = (char)input.ReadUInt16();
        });
    }

    private T[] ReadVector<T>(Func<T> read, int minimumBytes)
    {
        int count = ReadCount(minimumBytes);

        if (count == 0)
            return [];

        T[]? entries = DiscardPrograms ? null : new T[count];

        for (var index = 0; index < count; index++)
        {
            T entry = read();

            if (entries is not null)
                entries[index] = entry;
        }

        return entries ?? [];
    }

    private int ReadCount(int minimumBytes)
    {
        uint count = reader.ReadUInt32();
        long remaining = reader.BaseStream.Length - reader.BaseStream.Position;

        if (count > remaining / minimumBytes)
            throw new InvalidDataException("Invalid AA2Unlimited module record count.");

        return (int)count;
    }

    private static void CheckDepth(int depth)
    {
        if (depth >= MaximumDepth)
            throw new InvalidDataException("AA2Unlimited module nesting is too deep.");
    }

    private sealed class BoundedModuleStream(Stream source, long length) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;

        public override long Position
        {
            get => source.Position;
            set => throw new NotSupportedException();
        }

        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, length - Position);

            return source.Read(buffer[..count]);
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int ReadByte() => Position < length ? source.ReadByte() : -1;

        public override void Flush()
        {
        }

        public override void SetLength(long size)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }
}