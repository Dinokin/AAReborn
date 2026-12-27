using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Modules.Triggers;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private static readonly Operations Catalog = BuildOperations();

    private static Operations BuildOperations()
    {
        var operations = new Operations();
        AddStorageOperations(operations);
        operations.Expression(AauIntegerOpcode.GetTriggeringCard, static (invocation, _) => invocation.TriggeringCard());
        operations.Expression(AauIntegerOpcode.GetThisCard, static (invocation, _) => new AauValue(invocation.Owner));
        operations.Expression(AauIntegerOpcode.GetEventID, static (invocation, _) => new AauValue((int)invocation.Signal.Id));
        operations.Expression(AauIntegerOpcode.GetPC, static (invocation, _) => new AauValue(invocation.Session.ScriptPlayerSeat));
        operations.Expression(AauBooleanOpcode.IsSeatFilled, static (invocation, operands) => invocation.HasMember(operands[0].Integer));
        operations.Expression(AauIntegerOpcode.GetRandomInt, static (invocation, operands) => invocation.RandomInteger(operands));
        operations.Expression(AauFloatOpcode.GetRandomFloat, static (invocation, operands) => new AauValue(invocation.RandomFloat(operands[0].Float, operands[1].Float)));
        operations.Expression(AauBooleanOpcode.RollInt, static (invocation, operands) => invocation.RollChance(operands[0]));
        operations.Expression(AauBooleanOpcode.RollFloat, static (invocation, operands) => invocation.RollChance(operands[0]));
        operations.Action(AauActionOpcode.AutoPC, static (invocation, operands) => invocation.Session.AutoPlayer = operands[0].Boolean);
        operations.Action(AauActionOpcode.Notification, static (invocation, operands) => invocation.Session._game.ShowModuleNotice(operands[0].String, operands[1].Boolean));
        operations.Action(AauActionOpcode.WriteLog, static (_, operands) => Assets.Log?.Write(operands[0].String));
        operations.Expression(AauBooleanOpcode.GetAutoPC, static (_, _) => new AauValue(GameSession.EffectiveAutoPlayer));
        operations.Expression(AauIntegerOpcode.GetKeyPressVal, static (invocation, _) => new AauValue((invocation.Signal.Context as KeyContext)?.Code ?? -1));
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

    internal sealed partial record Invocation(AauModuleSession Session, int Owner, Guid OwnerId, AauTriggerEvent Signal)
    {
        internal int? EncounterRouteFlags { get; set; }

        internal HashSet<ModuleActorIdentity>? CancelledNpcRoutines { get; set; }

        internal AauValue TriggeringCard() => new(Signal.Id is AauEventId.KeyPressed or AauEventId.EncounterPositionChanged or AauEventId.EncounterEnded ? Session.ScriptPlayerSeat : Signal.Seat);

        internal void Apply(int opcode, AauValue[] operands)
        {
            Catalog.Actions[(AauActionOpcode)opcode](this, operands);
        }

        internal AauValue Evaluate(AauOperationKey opcode, AauValue[] operands) => Catalog.Expressions[opcode](this, operands);

        internal int Draw() => Signal.Draw?.Invoke() ?? CampusRandom.Draw();

        internal float RandomFloat(float minimum, float maximum) => minimum + Draw() / (short.MaxValue / (maximum - minimum));

        internal AauValue RandomInteger(AauValue[] operands)
        {
            int width = unchecked(operands[1].Integer - operands[0].Integer + 1);

            return width == 0 ? default : new AauValue(unchecked(operands[0].Integer + Draw() % width));
        }

        internal AauValue RollChance(AauValue chance) => new(chance.Type == AauValueKind.Integer ? chance.Integer > 0 && 1 + Draw() % 100 <= chance.Integer : chance.Float > 0 && RandomFloat(0, 1) <= chance.Float);

        internal AauValue HasMember(int seat) => new(Session._members.ContainsKey(seat));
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
            Expressions.Add(new AauOperationKey(AauOperationKind.Expression, AauValueKind.Integer, (int)opcode), handler);
        }

        internal void Expression(AauBooleanOpcode opcode, Func<Invocation, AauValue[], AauValue> handler)
        {
            Expressions.Add(new AauOperationKey(AauOperationKind.Expression, AauValueKind.Boolean, (int)opcode), handler);
        }

        internal void Expression(AauFloatOpcode opcode, Func<Invocation, AauValue[], AauValue> handler)
        {
            Expressions.Add(new AauOperationKey(AauOperationKind.Expression, AauValueKind.Float, (int)opcode), handler);
        }

        internal void Expression(AauStringOpcode opcode, Func<Invocation, AauValue[], AauValue> handler)
        {
            Expressions.Add(new AauOperationKey(AauOperationKind.Expression, AauValueKind.String, (int)opcode), handler);
        }
    }
}