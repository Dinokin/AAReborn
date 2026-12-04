using System.Buffers.Binary;
using System.Collections.ObjectModel;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class;

namespace AAReborn.Formats.Reborn;

internal readonly record struct AauStoredValue
{
    internal AauStoredValue(AauValue scalar)
    {
        Scalar = scalar;
    }

    internal AauStoredValue(IReadOnlyList<AauStoredValue> list)
    {
        List = list;
    }

    internal AauStoredValue(IReadOnlyDictionary<string, AauStoredValue> table)
    {
        Table = table;
    }

    internal AauValue Scalar { get; }
    internal IReadOnlyList<AauStoredValue>? List { get; }
    internal IReadOnlyDictionary<string, AauStoredValue>? Table { get; }
    internal AauValueKind Type => Scalar.Type;
    internal int Integer => Scalar.Integer;
    internal bool Boolean => Scalar.Boolean;
    internal float Float => Scalar.Float;
    internal string String => Scalar.String;

    internal AauStoredValue Field(string key)
    {
        return Table?.GetValueOrDefault(key) ?? default;
    }

    public static implicit operator AauStoredValue(AauValue scalar)
    {
        return new AauStoredValue(scalar);
    }
}

internal readonly record struct AauRelationshipPoints(int Love, int Like, int Dislike, int Hate)
{
    internal AauStoredValue ToStoredValue()
    {
        return new AauStoredValue([new AauValue(Love), new AauValue(Like), new AauValue(Dislike), new AauValue(Hate)]);
    }

    internal static AauRelationshipPoints? FromStoredValue(AauStoredValue stored)
    {
        if (stored.List is [{ Type: AauValueKind.Integer } love, { Type: AauValueKind.Integer } like, { Type: AauValueKind.Integer } dislike, { Type: AauValueKind.Integer } hate])
            return new AauRelationshipPoints(love.Integer, like.Integer, dislike.Integer, hate.Integer);

        return null;
    }
}

internal sealed record AauEncounterResume(int InitiatorSeat, int RecipientSeat, int? PlayerSeat, int? TargetSeat);

internal sealed record AauModuleMemberSave(IReadOnlyDictionary<string, AauStoredValue> CardStorage, IReadOnlyDictionary<string, AauValue> Globals, int ActiveStyle)
{
    internal IReadOnlyDictionary<string, AauValue> Modifiers { get; init; } = ReadOnlyDictionary<string, AauValue>.Empty;
}

internal sealed partial record AauModuleSave(IReadOnlyDictionary<string, AauStoredValue> ClassStorage, IReadOnlyDictionary<int, AauModuleMemberSave> Members)
{
    private const byte BaseVersion = 1;
    private const byte ExtendedVersion = 2;
    private const byte CompoundStorageVersion = 4;
    private const byte WorldVersion = 5;
    internal const int MinimumPayloadBytes = sizeof(byte) + 2 * sizeof(int);
    private const int MinimumMemberBytes = 5 * sizeof(int);
    private const int MinimumMapEntryBytes = sizeof(int) + sizeof(byte);
    private const int MinimumSnapshotEntryBytes = 5 * sizeof(int);
    internal const int MaximumStorageDepth = 32;
    internal const int MaximumListEntries = 65536;
    internal const string ClassNameStorageKey = "class_name";
    internal const string CardStyleStorageKey = "m_currCardStyle";
    private const string RebornStoragePrefix = "\0AAReborn.";
    internal const string ImportedStorageKey = RebornStoragePrefix + "ImportedClassStorage";
    private const int NoEncounterSeat = -1;

    private enum CompoundStorageKind : byte
    {
        List = 5,
        Table = 6
    }

    private delegate T ReadMapValue<T>(ref PayloadReader reader);

    internal AauEncounterResume? Encounter { get; init; }
    internal AauModuleWorldSave? World { get; init; }

    internal bool HasStoredModuleValues
    {
        get
        {
            foreach (string key in ClassStorage.Keys)
                if (key != ClassNameStorageKey && !IsRebornStorageKey(key))
                    return true;

            foreach (var member in Members.Values)
                foreach (string key in member.CardStorage.Keys)
                    if (key != CardStyleStorageKey && !IsRebornStorageKey(key))
                        return true;

            return false;
        }
    }

    internal static bool IsRebornStorageKey(string key)
    {
        return key.StartsWith(RebornStoragePrefix, StringComparison.Ordinal);
    }

    internal static bool SupportsVersion(byte version)
    {
        return version is BaseVersion or ExtendedVersion or CompoundStorageVersion or WorldVersion;
    }

    internal static AauModuleSave? Read(ReadOnlyMemory<byte> payload)
    {
        if (payload.Length < MinimumPayloadBytes || !SupportsVersion(payload.Span[0]))
            return null;

        var version = payload.Span[0];
        try
        {
            var reader = new PayloadReader(payload[sizeof(byte)..]);
            var classStorage = ReadStorage(ref reader, version);
            var count = reader.Count(MinimumMemberBytes, ClassData.SeatCount);
            var members = new Dictionary<int, AauModuleMemberSave>(count);
            for (var index = 0; index < count; index++)
            {
                var seat = reader.Int32();
                if ((uint)seat >= ClassData.SeatCount || members.ContainsKey(seat))
                    return null;

                members.Add(seat, ReadMember(ref reader, version));
            }

            var encounter = version >= ExtendedVersion ? ReadEncounter(ref reader) : null;
            var world = version == WorldVersion ? ReadWorld(ref reader) : null;
            if (reader.Remaining != 0 || world is not null && encounter is not null)
                return null;

            return new AauModuleSave(classStorage, members) { Encounter = encounter, World = world };
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    internal void Write(BinaryWriter writer)
    {
        var version = BaseVersion;
        if (World is not null)
            version = WorldVersion;
        else if (ClassStorage.Values.Any(IsCompound) || Members.Values.Any(HasExtendedStorage))
            version = CompoundStorageVersion;
        else if (Encounter is not null)
            version = ExtendedVersion;

        writer.Write(version);
        WriteMap(writer, ClassStorage, WriteStoredValue);
        writer.Write(Members.Count);
        foreach (var (seat, member) in Members.OrderBy(static entry => entry.Key))
        {
            writer.Write(seat);
            WriteMember(writer, member, version);
        }

        if (version >= ExtendedVersion)
            WriteEncounter(writer);
        if (World != null)
            WriteWorld(writer, World);
    }

    private static bool HasExtendedStorage(AauModuleMemberSave member)
    {
        return member.CardStorage.Values.Any(IsCompound);
    }

    private static bool IsCompound(AauStoredValue stored)
    {
        return stored.List is not null || stored.Table is not null;
    }

    private static AauModuleMemberSave ReadMember(ref PayloadReader reader, byte version)
    {
        var cardStorage = ReadStorage(ref reader, version);
        var globals = ReadMap(ref reader);
        var modifiers = ReadMap(ref reader);
        var member = new AauModuleMemberSave(cardStorage, globals, reader.Int32()) { Modifiers = modifiers };
        if (version == ExtendedVersion)
            foreach (var (key, stored) in ReadLegacyRelationships(ref reader))
                cardStorage.TryAdd(key, stored);

        return member;
    }

    private static void WriteMember(BinaryWriter writer, AauModuleMemberSave member, byte version)
    {
        WriteMap(writer, member.CardStorage, WriteStoredValue);
        WriteMap(writer, member.Globals);
        WriteMap(writer, member.Modifiers);
        writer.Write(member.ActiveStyle);
        if (version == ExtendedVersion)
            writer.Write(0);
    }

    private static Dictionary<string, AauStoredValue> ReadLegacyRelationships(ref PayloadReader reader)
    {
        return ReadMap(ref reader, 2 * sizeof(int), ReadTargets);

        static AauStoredValue ReadTargets(ref PayloadReader targets)
        {
            return new AauStoredValue(ReadMap(ref targets, MinimumSnapshotEntryBytes, ReadPoints));
        }

        static AauStoredValue ReadPoints(ref PayloadReader points)
        {
            return new AauRelationshipPoints(points.Int32(), points.Int32(), points.Int32(), points.Int32()).ToStoredValue();
        }
    }

    private static Dictionary<string, AauStoredValue> ReadStorage(ref PayloadReader reader, byte version)
    {
        return ReadMap<AauStoredValue>(ref reader, MinimumMapEntryBytes, version >= CompoundStorageVersion ? ReadStoredValue : ReadStoredScalar);
    }

    private static AauStoredValue ReadStoredScalar(ref PayloadReader reader)
    {
        return ReadValue(ref reader);
    }

    private static AauStoredValue ReadStoredValue(ref PayloadReader reader)
    {
        return ReadStoredValue(ref reader, 0);
    }

    private static AauStoredValue ReadStoredValue(ref PayloadReader reader, int depth)
    {
        if (depth >= MaximumStorageDepth)
            throw new InvalidDataException("Module storage is nested too deeply.");

        var kind = reader.Byte();
        switch ((CompoundStorageKind)kind)
        {
            case CompoundStorageKind.List:
                var entries = new AauStoredValue[reader.Count(sizeof(byte), MaximumListEntries)];
                for (var index = 0; index < entries.Length; index++)
                    entries[index] = ReadChild(ref reader);
                return new AauStoredValue(entries);
            case CompoundStorageKind.Table:
                return new AauStoredValue(ReadMap(ref reader, MinimumMapEntryBytes, ReadChild));
            default:
                return ReadScalarValue(ref reader, (AauValueKind)kind);
        }

        AauStoredValue ReadChild(ref PayloadReader child)
        {
            return ReadStoredValue(ref child, depth + 1);
        }
    }

    private static void WriteStoredValue(BinaryWriter writer, AauStoredValue stored)
    {
        WriteStoredValue(writer, stored, 0);
    }

    private static void WriteStoredValue(BinaryWriter writer, AauStoredValue stored, int depth)
    {
        if (depth >= MaximumStorageDepth)
            throw new InvalidDataException("Module storage is nested too deeply.");

        if (stored.List is { } list)
        {
            if (list.Count > MaximumListEntries)
                throw new InvalidDataException("Module storage list is too large.");

            writer.Write((byte)CompoundStorageKind.List);
            writer.Write(list.Count);
            foreach (var entry in list)
                WriteChild(writer, entry);
        }
        else if (stored.Table is { } table)
        {
            writer.Write((byte)CompoundStorageKind.Table);
            WriteMap(writer, table, WriteChild);
        }
        else
        {
            WriteValue(writer, stored.Scalar);
        }

        void WriteChild(BinaryWriter output, AauStoredValue child)
        {
            WriteStoredValue(output, child, depth + 1);
        }
    }

    private static AauEncounterResume? ReadEncounter(ref PayloadReader reader)
    {
        switch (reader.Byte())
        {
            case 0:
                return null;
            case 1:
                var initiator = reader.Int32();
                var recipient = reader.Int32();
                var player = reader.Int32();
                var target = reader.Int32();
                if ((uint)initiator >= ClassData.SeatCount || (uint)recipient >= ClassData.SeatCount || initiator == recipient ||
                    player is < NoEncounterSeat or >= ClassData.SeatCount || target is < NoEncounterSeat or >= ClassData.SeatCount)
                    throw new InvalidDataException("Invalid scripted encounter seat.");

                return new AauEncounterResume(initiator, recipient, player == NoEncounterSeat ? null : player, target == NoEncounterSeat ? null : target);
            default:
                throw new InvalidDataException("Invalid scripted encounter flag.");
        }
    }

    private void WriteEncounter(BinaryWriter writer)
    {
        writer.Write(Encounter is not null);
        if (Encounter is not { })
            return;

        writer.Write(Encounter.InitiatorSeat);
        writer.Write(Encounter.RecipientSeat);
        writer.Write(Encounter.PlayerSeat ?? NoEncounterSeat);
        writer.Write(Encounter.TargetSeat ?? NoEncounterSeat);
    }

    private static Dictionary<string, AauValue> ReadMap(ref PayloadReader reader)
    {
        return ReadMap(ref reader, MinimumMapEntryBytes, ReadValue);
    }

    private static Dictionary<string, T> ReadMap<T>(ref PayloadReader reader, int minimumEntryBytes, ReadMapValue<T> read)
    {
        var count = reader.Count(minimumEntryBytes);
        var map = new Dictionary<string, T>(StringComparer.Ordinal);
        for (var index = 0; index < count; index++)
        {
            var name = reader.Text();
            if (!map.TryAdd(name, read(ref reader)))
                throw new InvalidDataException("Duplicate module state key.");
        }

        return map;
    }

    private static AauValue ReadValue(ref PayloadReader reader)
    {
        return ReadScalarValue(ref reader, (AauValueKind)reader.Byte());
    }

    private static AauValue ReadScalarValue(ref PayloadReader reader, AauValueKind kind)
    {
        return kind switch
        {
            AauValueKind.Invalid => default,
            AauValueKind.Integer => new AauValue(reader.Int32()),
            AauValueKind.Boolean => new AauValue(reader.Boolean()),
            AauValueKind.Float => new AauValue(reader.Single()),
            AauValueKind.String => new AauValue(reader.Text()),
            _ => throw new InvalidDataException("Unknown module state type.")
        };
    }

    private static void WriteMap(BinaryWriter writer, IReadOnlyDictionary<string, AauValue> map)
    {
        WriteMap(writer, map, WriteValue);
    }

    private static void WriteMap<T>(BinaryWriter writer, IReadOnlyDictionary<string, T> map, Action<BinaryWriter, T> write)
    {
        writer.Write(map.Count);
        foreach (var (name, entry) in map.OrderBy(static entry => entry.Key, StringComparer.Ordinal))
        {
            WriteText(writer, name);
            write(writer, entry);
        }
    }

    private static void WriteValue(BinaryWriter writer, AauValue entry)
    {
        writer.Write((byte)entry.Type);
        switch (entry.Type)
        {
            case AauValueKind.Invalid:
                break;
            case AauValueKind.Integer:
                writer.Write(entry.Integer);
                break;
            case AauValueKind.Boolean:
                writer.Write(entry.Boolean);
                break;
            case AauValueKind.Float:
                writer.Write(entry.Float);
                break;
            case AauValueKind.String:
                WriteText(writer, entry.String);
                break;
            default:
                throw new InvalidDataException("Unknown module state type.");
        }
    }

    private static void WriteText(BinaryWriter writer, string text)
    {
        writer.Write(text.Length);
        foreach (var codeUnit in text)
            writer.Write((ushort)codeUnit);
    }

    private ref struct PayloadReader(ReadOnlyMemory<byte> payload)
    {
        private ReadOnlyMemory<byte> _remaining = payload;
        internal int Remaining => _remaining.Length;

        internal int Count(int entryBytes, int maximum = int.MaxValue)
        {
            var count = Int32();
            if (count < 0 || count > maximum || count > Remaining / entryBytes)
                throw new InvalidDataException("Invalid module state count.");

            return count;
        }

        internal string Text()
        {
            var characters = new char[Count(sizeof(char))];
            foreach (ref var codeUnit in characters.AsSpan())
                codeUnit = (char)BinaryPrimitives.ReadUInt16LittleEndian(Take(sizeof(ushort)).Span);

            return new string(characters);
        }

        internal byte Byte()
        {
            return Take(sizeof(byte)).Span[0];
        }

        internal bool Boolean()
        {
            return Byte() switch
            {
                0 => false,
                1 => true,
                _ => throw new InvalidDataException("Invalid module state Boolean.")
            };
        }

        internal int Int32()
        {
            return BinaryPrimitives.ReadInt32LittleEndian(Take(sizeof(int)).Span);
        }

        internal uint UInt32()
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(Take(sizeof(uint)).Span);
        }

        internal float Single()
        {
            return BinaryPrimitives.ReadSingleLittleEndian(Take(sizeof(float)).Span);
        }

        internal double Double()
        {
            return BinaryPrimitives.ReadDoubleLittleEndian(Take(sizeof(double)).Span);
        }

        internal Guid Identity()
        {
            var identity = new Guid(Take(GuidBytes).Span);
            if (identity == Guid.Empty)
                throw new InvalidDataException("Invalid module character identity.");

            return identity;
        }

        internal ReadOnlyMemory<byte> Bytes(int maximum)
        {
            return Take(Count(sizeof(byte), maximum));
        }

        private ReadOnlyMemory<byte> Take(int byteCount)
        {
            if (byteCount > Remaining)
                throw new InvalidDataException("Truncated module state.");

            var field = _remaining[..byteCount];
            _remaining = _remaining[byteCount..];

            return field;
        }
    }
}
