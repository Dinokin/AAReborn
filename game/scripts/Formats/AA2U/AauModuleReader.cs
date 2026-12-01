namespace AAReborn.Formats.AA2U;

internal sealed class AauModuleReader(BinaryReader reader, bool discardPrograms = false)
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

    internal bool DiscardPrograms { get; private set; } = discardPrograms;

    internal static AauModule ReadLoose(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));

        return ReadLooseModule(reader);
    }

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
            int count = (int)Math.Min(buffer.Length, length - Position);

            return source.Read(buffer[..count]);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return Read(buffer.AsSpan(offset, count));
        }

        public override int ReadByte()
        {
            return Position < length ? source.ReadByte() : -1;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long size)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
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
        int count = ReadCount(MinimumStorageEntryBytes, MaximumRows);
        var storage = DiscardPrograms ? null : new Dictionary<string, AauValue>(count, StringComparer.Ordinal);
        for (int index = 0; index < count; index++)
        {
            string key = ReadText();
            var entry = ReadValue();
            storage?.TryAdd(key, entry);
        }

        return storage ?? AauModuleCardData.Empty.CardStorage;
    }

    private AauModule ReadModule()
    {
        var name = ReadText();
        var description = ReadText();
        var triggers = ReadVector(ReadTrigger, MinimumTriggerBytes);
        var globals = ReadGlobals();
        var dependencies = ReadVector(ReadText, sizeof(int));

        return DiscardPrograms ? null! : new(name, description, triggers, globals) { Dependencies = dependencies };
    }

    private AauTrigger ReadTrigger()
    {
        var name = ReadText();
        var events = ReadVector(ReadEvent, MinimumEventBytes);
        var locals = ReadVector(ReadVariable, MinimumVariableBytes);
        var actions = ReadActions(0);

        return DiscardPrograms ? null! : new(name, events, locals, actions);
    }

    private AauEventBinding ReadEvent()
    {
        int id = reader.ReadInt32();
        var parameters = ReadExpressions(0);

        return DiscardPrograms ? null! : new(id, parameters);
    }

    private AauGlobal ReadGlobal()
    {
        var type = ReadKind();
        var name = ReadText();
        var initial = ReadValue();
        var current = ReadValue();
        bool initialized = reader.ReadBoolean();

        return DiscardPrograms ? null! : new(type, name, initial, current) { Initialized = initialized };
    }

    private AauVariable ReadVariable()
    {
        var type = ReadKind();
        var name = ReadText();
        var initial = ReadExpression(0);

        return DiscardPrograms ? null! : new(type, name, initial);
    }

    private AauAction[] ReadActions(int depth)
    {
        return ReadVector(() => ReadAction(depth), MinimumActionBytes);
    }

    private AauAction ReadAction(int depth)
    {
        CheckDepth(depth);

        int id = reader.ReadInt32();
        var parameters = ReadExpressions(0);
        var children = ReadActions(depth + 1);

        return DiscardPrograms ? null! : new(id, parameters, children);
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
                var constant = ReadValue();
                return DiscardPrograms ? null! : new(type, id) { Constant = constant };
            case AauStructuralExpression.Variable:
                var name = ReadText();
                return DiscardPrograms ? null! : new(type, id) { Variable = name };
            case AauStructuralExpression.NamedConstant:
                int selector = reader.ReadInt32();
                return DiscardPrograms ? null! : new(type, id) { Selector = selector };
            default:
                var parameters = ReadExpressions(depth + 1);
                return DiscardPrograms ? null! : new(type, id) { Parameters = parameters };
        }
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
        if (DiscardPrograms)
        {
            reader.BaseStream.Position += (long)length * sizeof(char);

            return "";
        }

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

        var entries = DiscardPrograms ? null : new T[count];
        for (int index = 0; index < count; index++)
        {
            var entry = read();
            if (entries is not null)
                entries[index] = entry;
        }

        return entries ?? [];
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
