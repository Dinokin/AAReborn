using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private static readonly Operations Catalog = BuildOperations();

    private static Operations BuildOperations()
    {
        var operations = new Operations();
        AddStorageOperations(operations);
        AddInputOperations(operations);
        operations.Action(AauActionOpcode.SetPC, static (invocation, operands) => invocation.Session.SelectScriptPlayer(invocation.Signal, operands[0].Integer));
        operations.Action(AauActionOpcode.KickOut, static (invocation, operands) => invocation.Session._game.KickModuleMember(invocation.Signal, operands[0].Integer));
        operations.Action(AauActionOpcode.AddToClass, static (invocation, operands) => invocation.Session._game.AddModuleMember(invocation.Signal, operands[0].Integer, unchecked((byte)operands[1].Integer) != 0, operands[2].String));
        AddRelationshipOperations(operations);
        AddWorldOperations(operations);
        AddNpcOperations(operations);
        AddConversationOperations(operations);
        AddCharacterOperations(operations);
        AddAppearanceOperations(operations);
        AddEncounterOperations(operations);
        operations.Action(AauActionOpcode.CallLuaProcedure, static (invocation, operands) => invocation.Session._compatibility.InvokeProcedure(invocation, operands[0].String));
        operations.Expression(AauIntegerOpcode.CallLuaIntFunction, static (invocation, operands) => invocation.Session._compatibility.InvokeInteger(operands[0].String));

        return operations;
    }

    static partial void AddWorldOperations(Operations operations);
    static partial void AddNpcOperations(Operations operations);
    static partial void AddConversationOperations(Operations operations);
    static partial void AddCharacterOperations(Operations operations);
    static partial void AddAppearanceOperations(Operations operations);
    static partial void AddEncounterOperations(Operations operations);

    private static void AddStorageOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.SetCardStorageInt, static (invocation, operands) => invocation.WriteCard(operands));
        operations.Action(AauActionOpcode.SetCardStorageFloat, static (invocation, operands) => invocation.WriteCard(operands));
        operations.Action(AauActionOpcode.SetCardStorageString, static (invocation, operands) => invocation.WriteCard(operands));
        operations.Action(AauActionOpcode.SetCardStorageBool, static (invocation, operands) => invocation.WriteCard(operands));
        operations.Action(AauActionOpcode.RemoveCardStorageInt, static (invocation, operands) => invocation.RemoveCard(operands, AauValueKind.Integer));
        operations.Action(AauActionOpcode.RemoveCardStorageFloat, static (invocation, operands) => invocation.RemoveCard(operands, AauValueKind.Float));
        operations.Action(AauActionOpcode.RemoveCardStorageString, static (invocation, operands) => invocation.RemoveCard(operands, AauValueKind.String));
        operations.Action(AauActionOpcode.RemoveCardStorageBool, static (invocation, operands) => invocation.RemoveCard(operands, AauValueKind.Boolean));
        operations.Action(AauActionOpcode.SetClassStorageInt, static (invocation, operands) => invocation.WriteClass(operands));
        operations.Action(AauActionOpcode.SetClassStorageFloat, static (invocation, operands) => invocation.WriteClass(operands));
        operations.Action(AauActionOpcode.SetClassStorageString, static (invocation, operands) => invocation.WriteClass(operands));
        operations.Action(AauActionOpcode.SetClassStorageBool, static (invocation, operands) => invocation.WriteClass(operands));
        operations.Expression(AauIntegerOpcode.GetCardStorageInt, static (invocation, operands) => invocation.ReadCard(operands));
        operations.Expression(AauFloatOpcode.GetCardStorageFloat, static (invocation, operands) => invocation.ReadCard(operands));
        operations.Expression(AauStringOpcode.GetCardStorageString, static (invocation, operands) => invocation.ReadCard(operands));
        operations.Expression(AauBooleanOpcode.GetCardStorageBool, static (invocation, operands) => invocation.ReadCard(operands));
        operations.Expression(AauIntegerOpcode.GetClassStorageInt, static (invocation, operands) => invocation.ReadClass(operands));
        operations.Expression(AauFloatOpcode.GetClassStorageFloat, static (invocation, operands) => invocation.ReadClass(operands));
        operations.Expression(AauStringOpcode.GetClassStorageString, static (invocation, operands) => invocation.ReadClass(operands));
        operations.Expression(AauBooleanOpcode.GetClassStorageBool, static (invocation, operands) => invocation.ReadClass(operands));
        operations.Expression(AauIntegerOpcode.GetTriggeringCard, static (invocation, _) => invocation.TriggeringCard());
        operations.Expression(AauIntegerOpcode.GetThisCard, static (invocation, _) => new(invocation.Owner));
        operations.Expression(AauIntegerOpcode.GetEventID, static (invocation, _) => new((int)invocation.Signal.Id));
        operations.Expression(AauIntegerOpcode.GetPC, static (invocation, _) => new(invocation.Session.ScriptPlayerSeat));
        operations.Expression(AauBooleanOpcode.IsSeatFilled, static (invocation, operands) => invocation.HasMember(operands[0].Integer));
        operations.Expression(AauIntegerOpcode.GetRandomInt, static (invocation, operands) => invocation.RandomInteger(operands));
        operations.Expression(AauFloatOpcode.GetRandomFloat, static (invocation, operands) => new(invocation.RandomFloat(operands[0].Float, operands[1].Float)));
        operations.Expression(AauBooleanOpcode.RollInt, static (invocation, operands) => invocation.RollChance(operands[0]));
        operations.Expression(AauBooleanOpcode.RollFloat, static (invocation, operands) => invocation.RollChance(operands[0]));
    }

    internal static bool SupportsOperation(AauOperationKey operation)
    {
        return operation.Kind switch
        {
            AauOperationKind.Event => Enum.IsDefined((AauEventId)operation.Id),
            AauOperationKind.Action => Catalog.Actions.ContainsKey((AauActionOpcode)operation.Id),
            AauOperationKind.Expression => Catalog.Expressions.ContainsKey(operation),
            _ => false
        };
    }

    internal sealed record Invocation(AauModuleSession Session, int Owner, Guid OwnerId, AauTriggerEvent Signal)
    {
        internal int? EncounterRouteFlags { get; set; }

        internal HashSet<ModuleActorIdentity>? CancelledNpcRoutines { get; set; }

        internal AauValue TriggeringCard()
        {
            return new(Signal.Id is AauEventId.KeyPressed or AauEventId.EncounterPositionChanged or AauEventId.EncounterEnded
                ? Session.ScriptPlayerSeat : Signal.Seat);
        }

        internal void Apply(int opcode, AauValue[] operands)
        {
            Catalog.Actions[(AauActionOpcode)opcode](this, operands);
        }

        internal AauValue Evaluate(AauOperationKey opcode, AauValue[] operands)
        {
            return Catalog.Expressions[opcode](this, operands);
        }

        internal int Draw()
        {
            return Signal.Draw?.Invoke() ?? CampusRandom.Draw();
        }

        internal float RandomFloat(float minimum, float maximum)
        {
            return minimum + Draw() / (short.MaxValue / (maximum - minimum));
        }

        internal AauValue RandomInteger(AauValue[] operands)
        {
            int width = unchecked(operands[1].Integer - operands[0].Integer + 1);

            return width == 0 ? default : new(unchecked(operands[0].Integer + Draw() % width));
        }

        internal AauValue RollChance(AauValue chance)
        {
            return new(chance.Type == AauValueKind.Integer
                ? chance.Integer > 0 && 1 + Draw() % 100 <= chance.Integer
                : chance.Float > 0 && RandomFloat(0, 1) <= chance.Float);
        }

        internal AauValue HasMember(int seat)
        {
            return new(Session._members.ContainsKey(seat));
        }

        internal AauValue ReadCard(AauValue[] operands)
        {
            return Session._members.TryGetValue(operands[0].Integer, out var member)
                ? ReadStoredValue(member.Storage, operands[1].String, operands[2]) : operands[2];
        }

        internal void WriteCard(AauValue[] operands)
        {
            if (!Session._members.TryGetValue(operands[0].Integer, out var member))
                return;

            member.Store(ResolveStorageKey(member.Storage, operands[1].String), operands[2]);
        }

        internal void RemoveCard(AauValue[] operands, AauValueKind kind)
        {
            if (!Session._members.TryGetValue(operands[0].Integer, out var member))
                return;
            string key = ResolveStorageKey(member.Storage, operands[1].String);
            if (!member.Storage.TryGetValue(key, out var existing) || existing.Type != kind)
                return;

            member.Storage.Remove(key);
            member.StorageChanged = true;
        }

        internal AauValue ReadClass(AauValue[] operands)
        {
            return ReadStoredValue(Session._classStorage, operands[0].String, operands[1]);
        }

        internal void WriteClass(AauValue[] operands)
        {
            var storage = Session._classStorage;
            storage[ResolveStorageKey(storage, operands[0].String)] = operands[1];
        }

        private AauValue ReadStoredValue(Dictionary<string, AauStoredValue> storage, string key, AauValue fallback)
        {
            if (!storage.TryGetValue(key, out var stored) && (!NeedsImportedStorageKey(key) || !storage.TryGetValue(NarrowStorageKey(key), out stored)))
                return fallback;

            return (stored.Type, fallback.Type) switch
            {
                (AauValueKind.Integer, AauValueKind.Float) => new((float)stored.Integer),
                (AauValueKind.Float, AauValueKind.Integer) => new(unchecked((int)stored.Float)),
                _ => stored.Type == fallback.Type ? stored.Scalar : fallback
            };
        }

        private string ResolveStorageKey(Dictionary<string, AauStoredValue> storage, string key)
        {
            if (!NeedsImportedStorageKey(key) || storage.ContainsKey(key))
                return key;

            string narrowed = NarrowStorageKey(key);
            return storage.ContainsKey(narrowed) ? narrowed : key;
        }

        private bool NeedsImportedStorageKey(string key)
        {
            return Session._usesImportedStorageKeys && NeedsNarrowStorageKey(key);
        }
    }

    private static bool NeedsNarrowStorageKey(string key)
    {
        return key.AsSpan().IndexOfAnyInRange('\u0100', char.MaxValue) >= 0;
    }

    private static string NarrowStorageKey(string key)
    {
        // AAU narrows each UTF-16 code unit to a byte for its JSON object key.
        return string.Create(key.Length, key, Narrow);

        static void Narrow(Span<char> destination, string source)
        {
            for (int index = 0; index < source.Length; index++)
                destination[index] = (char)(byte)source[index];
        }
    }

    private sealed class Operations
    {
        internal Dictionary<AauActionOpcode, Action<Invocation, AauValue[]>> Actions { get; } = [];
        internal Dictionary<AauOperationKey, Func<Invocation, AauValue[], AauValue>> Expressions { get; } = [];

        internal void Action(AauActionOpcode opcode, Action<Invocation, AauValue[]> handler)
        {
            Actions.Add(opcode, handler);
        }

        internal void Expression(AauIntegerOpcode opcode, Func<Invocation, AauValue[], AauValue> handler)
        {
            Expressions.Add(new(AauOperationKind.Expression, AauValueKind.Integer, (int)opcode), handler);
        }

        internal void Expression(AauBooleanOpcode opcode, Func<Invocation, AauValue[], AauValue> handler)
        {
            Expressions.Add(new(AauOperationKind.Expression, AauValueKind.Boolean, (int)opcode), handler);
        }

        internal void Expression(AauFloatOpcode opcode, Func<Invocation, AauValue[], AauValue> handler)
        {
            Expressions.Add(new(AauOperationKind.Expression, AauValueKind.Float, (int)opcode), handler);
        }

        internal void Expression(AauStringOpcode opcode, Func<Invocation, AauValue[], AauValue> handler)
        {
            Expressions.Add(new(AauOperationKind.Expression, AauValueKind.String, (int)opcode), handler);
        }
    }
}
