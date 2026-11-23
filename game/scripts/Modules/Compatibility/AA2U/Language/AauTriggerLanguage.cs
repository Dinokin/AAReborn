using AAReborn.Formats.AA2U;

namespace AAReborn.Modules.Compatibility.AA2U.Language;

internal sealed record AauInvocationCallbacks(Action<int, AauValue[]> Action, Func<AauValueType, int, AauValue[], AauValue> Expression);

internal sealed class AauBoundTrigger(string name, Action<AauValue[], AauInvocationCallbacks> execute)
{
    internal string Name { get; } = name;

    internal void Execute(AauValue[] globals, AauInvocationCallbacks callbacks)
    {
        execute(globals, callbacks);
    }
}

internal static partial class AauTriggerLanguage
{
    private enum FlowAction
    {
        SetVariable = 1,
        If = 2,
        ElseIf = 3,
        Else = 4,
        ConditionalJump = 5,
        Loop = 6,
        BreakIf = 7,
        ContinueIf = 8,
        ForLoop = 9,
        End = 11,
        EndIf = 17
    }

    private enum BooleanExpression
    {
        And = 4,
        Or = 5,
        IntegerGreaterOrEqual = 7,
        Not = 11
    }

    private const int IntegerAdd = 5;

    private abstract record Operand(AauValueType Type);
    private sealed record Immediate(AauValue Constant) : Operand(Constant.Type);
    private sealed record Variable(AauValueType Type, int Slot, bool Global) : Operand(Type);
    private sealed record Function(AauValueType Type, AauValueType LookupType, int Id, Operand[] Arguments) : Operand(Type);
    private sealed record Instruction(int Id, Operand[] Arguments);

    internal static bool HandlesAction(int id)
    {
        return (FlowAction)id switch
        {
            FlowAction.SetVariable or FlowAction.If or FlowAction.ElseIf or FlowAction.Else => true,
            FlowAction.ConditionalJump or FlowAction.Loop or FlowAction.BreakIf or FlowAction.ContinueIf or FlowAction.ForLoop => true,
            FlowAction.End or FlowAction.EndIf => true,
            _ => false
        };
    }

    internal static bool HandlesExpression(AauValueType type, int id)
    {
        return (AauExpressionRecord)id switch
        {
            AauExpressionRecord.Literal or AauExpressionRecord.Variable or AauExpressionRecord.NamedConstant => type != AauValueType.Invalid,
            _ => type == AauValueType.Boolean && IsShortCircuit(id)
        };
    }

    internal static AauBoundTrigger Bind(AauTrigger trigger, IReadOnlyList<AauGlobal> globals)
    {
        var variables = new Dictionary<string, Variable>(StringComparer.Ordinal);
        for (int index = 0; index < globals.Count; index++)
            variables.TryAdd(globals[index].Name, new(globals[index].Type, index, Global: true));

        for (int index = 0; index < trigger.Locals.Count; index++)
            variables.TryAdd(trigger.Locals[index].Name, new(trigger.Locals[index].Type, index, Global: false));

        foreach (AauEvent subscription in trigger.Events)
        {
            var definition = AauOperationCatalog.Event(subscription.Id) ?? throw new InvalidDataException($"Unknown AA2U event {subscription.Id}.");
            BindArguments(definition, subscription.Parameters, variables);
        }

        var localDefaults = new Operand[trigger.Locals.Count];
        for (int index = 0; index < localDefaults.Length; index++)
        {
            AauVariable local = trigger.Locals[index];
            Operand initial = BindOperand(local.Default, variables);
            if (initial.Type != local.Type)
                throw new InvalidDataException($"AA2U local '{local.Name}' expects {local.Type}, but its initializer returns {initial.Type}.");

            localDefaults[index] = initial;
        }

        var lowered = Lower(trigger.Actions);
        var instructions = new Instruction[lowered.Count];
        for (int index = 0; index < instructions.Length; index++)
            instructions[index] = BindInstruction(lowered[index], variables);

        return new(trigger.Name, Execute);

        void Execute(AauValue[] currentGlobals, AauInvocationCallbacks callbacks)
        {
            var invocation = new Invocation(trigger.Name, currentGlobals, new AauValue[localDefaults.Length], callbacks);
            invocation.Execute(localDefaults, instructions);
        }
    }

    internal static IReadOnlyList<AauAction> Lower(IReadOnlyList<AauAction> actions)
    {
        var instructions = new List<AauAction>();
        LowerActions(actions, instructions);

        return instructions;
    }

    private static Instruction BindInstruction(AauAction action, Dictionary<string, Variable> variables)
    {
        var definition = AauOperationCatalog.Action(action.Id) ?? throw new InvalidDataException($"Unknown AA2U action {action.Id}.");
        Operand[] arguments = BindArguments(definition, action.Parameters, variables);
        if (action.Id == (int)FlowAction.SetVariable && (arguments[0] is not Variable || arguments[0].Type != arguments[1].Type))
            throw new InvalidDataException("AA2U Set Variable requires an assignment to a variable of the same type.");

        return new(action.Id, arguments);
    }

    private static Operand BindOperand(AauExpression expression, Dictionary<string, Variable> variables)
    {
        var definition = AauOperationCatalog.Expression(expression.Type, expression.Id)
            ?? throw new InvalidDataException($"Unknown AA2U expression {expression.Type}/{expression.Id}.");
        switch (expression)
        {
            case AauLiteralExpression literal:
                // DEVIATION: original passes the mismatched scalar to its consumer; now rejects it. Reason: the consumer expects a different union member.
                if (literal.Constant.Type != definition.ResultType)
                    throw new InvalidDataException($"AA2U constant has type {literal.Constant.Type}, but its expression returns {definition.ResultType}.");

                return new Immediate(literal.Constant);
            case AauVariableExpression reference:
                if (!variables.TryGetValue(reference.Name, out Variable? variable))
                    throw new InvalidDataException($"Undefined AA2U variable '{reference.Name}'.");

                // DEVIATION: original binds names regardless of type; now admits numeric aliases only. Reason: their union payload has a defined 32-bit representation.
                if (!AauValue.CanInterpretAs(variable.Type, definition.ResultType))
                    throw new InvalidDataException($"AA2U variable '{reference.Name}' is {variable.Type}, but its expression returns {definition.ResultType}.");

                return variable with
                {
                    Type = definition.ResultType
                };
            case AauNamedConstantExpression named:
                AauValue constant = AauOperationCatalog.NamedConstant(definition.ResultType, named.ConstantId)
                    ?? throw new InvalidDataException($"Unknown AA2U named constant {definition.ResultType}/{named.ConstantId}.");

                return new Immediate(constant);
            case AauCallExpression call:
                return new Function(definition.ResultType, expression.Type, expression.Id, BindArguments(definition, call.Parameters, variables));
            default:
                throw new InvalidDataException($"Invalid AA2U expression {expression.Type}/{expression.Id}.");
        }
    }

    private static Operand[] BindArguments(AauOperationDefinition definition, IReadOnlyList<AauExpression> expressions, Dictionary<string, Variable> variables)
    {
        CheckArgumentCount(definition, expressions.Count);
        var operands = new Operand[expressions.Count];
        for (int index = 0; index < operands.Length; index++)
        {
            Operand operand = BindOperand(expressions[index], variables);
            AauValueType expected = definition.Parameters[index];
            if (expected != AauValueType.Invalid && operand.Type != expected)
                throw new InvalidDataException($"AA2U {definition.Name} argument {index + 1} expects {expected}, but its expression returns {operand.Type}.");

            operands[index] = operand;
        }

        return operands;
    }

    private static void CheckArgumentCount(AauOperationDefinition definition, int count)
    {
        if (count != definition.Parameters.Count)
            throw new InvalidDataException($"AA2U {definition.Name} expects {definition.Parameters.Count} arguments, but received {count}.");
    }

    private static bool IsShortCircuit(int id)
    {
        return (BooleanExpression)id switch
        {
            BooleanExpression.And or BooleanExpression.Or => true,
            _ => false
        };
    }
}
