using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Modules.Triggers;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private readonly Dictionary<string, AauStoredValue> _classStorage;
    private readonly bool _usesImportedStorageKeys;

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
    }

    internal static Dictionary<string, AauStoredValue> StoreScalars(IReadOnlyDictionary<string, AauValue>? scalars)
    {
        var storage = new Dictionary<string, AauStoredValue>(StringComparer.Ordinal);

        if (scalars is not null)
            foreach ((string key, AauValue stored) in scalars)
                storage.Add(key, stored);

        return storage;
    }

    private static bool NeedsNarrowStorageKey(string key) => key.AsSpan().IndexOfAnyInRange('\u0100', char.MaxValue) >= 0;

    private static string NarrowStorageKey(string key)
    {
        // AAU narrows each UTF-16 code unit to a byte for its JSON object key.
        return string.Create(key.Length, key, Narrow);

        static void Narrow(Span<char> destination, string source)
        {
            for (var index = 0; index < source.Length; index++)
                destination[index] = (char)(byte)source[index];
        }
    }

    internal sealed partial record Invocation
    {
        internal AauValue ReadCard(AauValue[] operands) => Session._members.TryGetValue(operands[0].Integer, out ModuleMember? member) ? ReadStoredValue(member.Storage, operands[1].String, operands[2]) : operands[2];

        internal void WriteCard(AauValue[] operands)
        {
            if (!Session._members.TryGetValue(operands[0].Integer, out ModuleMember? member))
                return;

            member.Store(ResolveStorageKey(member.Storage, operands[1].String), operands[2]);
        }

        internal void RemoveCard(AauValue[] operands, AauValueKind kind)
        {
            if (!Session._members.TryGetValue(operands[0].Integer, out ModuleMember? member))
                return;

            string key = ResolveStorageKey(member.Storage, operands[1].String);

            if (!member.Storage.TryGetValue(key, out AauStoredValue existing) || existing.Type != kind)
                return;

            member.Storage.Remove(key);
            member.StorageChanged = true;
        }

        internal AauValue ReadClass(AauValue[] operands) => ReadStoredValue(Session._classStorage, operands[0].String, operands[1]);

        internal void WriteClass(AauValue[] operands)
        {
            Dictionary<string, AauStoredValue> storage = Session._classStorage;
            storage[ResolveStorageKey(storage, operands[0].String)] = operands[1];
        }

        private AauValue ReadStoredValue(Dictionary<string, AauStoredValue> storage, string key, AauValue fallback)
        {
            if (!storage.TryGetValue(key, out AauStoredValue stored) && (!NeedsImportedStorageKey(key) || !storage.TryGetValue(NarrowStorageKey(key), out stored)))
                return fallback;

            return (stored.Type, fallback.Type) switch
            {
                (AauValueKind.Integer, AauValueKind.Float) => new AauValue((float)stored.Integer),
                (AauValueKind.Float, AauValueKind.Integer) => new AauValue(unchecked((int)stored.Float)),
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

        private bool NeedsImportedStorageKey(string key) => Session._usesImportedStorageKeys && NeedsNarrowStorageKey(key);
    }
}