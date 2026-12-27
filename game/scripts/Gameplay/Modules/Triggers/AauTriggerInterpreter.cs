using AAReborn.Formats.AA2U;

namespace AAReborn.Gameplay.Modules.Triggers;

internal sealed record AauInvocation(AauExecutionBudget Budget, Action<int, AauValue[]> Action, Func<AauOperationKey, AauValue[], AauValue> Expression);
internal sealed class AauExecutionLimitException() : Exception("AA2Unlimited event execution limit reached.");

internal sealed class AauExecutionBudget(int limit = AauExecutionBudget.DefaultLimit)
{
    // DEVIATION: original resets an INT_MAX evaluation counter per trigger; now actions and evaluations share a bounded event budget. Reason: a looping attachment must not freeze a class.
    internal const int DefaultLimit = 50000;
    private int _remaining = limit;

    internal void Consume()
    {
        if (_remaining <= 0)
            throw new AauExecutionLimitException();

        _remaining--;
    }
}

internal static partial class AauTriggerInterpreter
{
    internal static void Execute(AauBoundTrigger trigger, AauInvocation invocation)
    {
        new Frame(trigger, invocation).Run();
    }

    private sealed class Frame(AauBoundTrigger bound, AauInvocation invocation)
    {
        private readonly AauValue[] _locals = bound.Trigger.Locals.Count == 0 ? [] : new AauValue[bound.Trigger.Locals.Count];
        private AauValue[][] _arguments = [];
        private int _depth;

        internal void Run()
        {
            for (var index = 0; index < _locals.Length; index++)
            {
                _locals[index] = Evaluate(bound.Trigger.Locals[index].Default);

                if (_locals[index].Type == AauValueKind.Invalid)
                    return;
            }

            for (var ip = 0; (uint)ip < bound.Instructions.Count; ip++)
            {
                invocation.Budget.Consume();
                AauAction action = bound.Instructions[ip];

                if ((AauActionOpcode)action.Id == AauActionOpcode.Assign)
                {
                    Assign(action.Parameters[0].Variable, Evaluate(action.Parameters[1]));

                    continue;
                }

                AauValue[]? operands = Arguments(action.Parameters);

                if (operands == null)
                    continue;

                switch ((AauActionOpcode)action.Id)
                {
                    case AauActionOpcode.JumpIf:
                        if (operands[1].Boolean)
                            ip = unchecked(ip + operands[0].Integer);

                        break;
                    case AauActionOpcode.EndExecution:
                        return;
                    case AauActionOpcode.ConditionalEndExecution:
                        if (operands[0].Boolean)
                            return;

                        break;
                    default:
                        invocation.Action(action.Id, operands);

                        break;
                }
            }
        }

        private void Assign(string variable, AauValue assigned)
        {
            if (bound.Globals.Count != 0 && bound.Globals.ContainsKey(variable))
                bound.Globals[variable] = assigned;
            else if (assigned.Type != AauValueKind.Invalid)
                _locals[bound.LocalSlots[variable]] = assigned;
        }

        private AauValue Evaluate(AauExpression expression)
        {
            invocation.Budget.Consume();

            switch ((AauStructuralExpression)expression.Id)
            {
                case AauStructuralExpression.Constant:
                    return expression.Constant;
                case AauStructuralExpression.Variable:
                    return bound.Globals.Count != 0 && bound.Globals.TryGetValue(expression.Variable, out AauValue global) ? global : _locals[bound.LocalSlots[expression.Variable]];
                case AauStructuralExpression.NamedConstant:
                    return AauOperationCatalog.NamedConstant(expression.Type, expression.Selector);
            }

            if (expression.Type == AauValueKind.Boolean)
                switch ((AauBooleanOpcode)expression.Id)
                {
                    case AauBooleanOpcode.And:
                        return new AauValue(Evaluate(expression.Parameters[0]).Boolean && Evaluate(expression.Parameters[1]).Boolean);
                    case AauBooleanOpcode.Or:
                        return new AauValue(Evaluate(expression.Parameters[0]).Boolean || Evaluate(expression.Parameters[1]).Boolean);
                }

            AauValue[]? operands = Arguments(expression.Parameters);

            if (operands == null)
                return default;

            var operation = new AauOperationKey(AauOperationKind.Expression, expression.Type, expression.Id);
            Func<AauValue[], AauValue>? primitive = AauPrimitiveOperations.Find(operation);

            return primitive != null ? primitive(operands) : invocation.Expression(operation, operands);
        }

        private AauValue[]? Arguments(IReadOnlyList<AauExpression> expressions)
        {
            if (expressions.Count == 0)
                return [];

            if (_depth == _arguments.Length)
                Array.Resize(ref _arguments, Math.Max(2, _depth * 2));

            AauValue[] operands = _arguments[_depth];

            if (operands is null || operands.Length != expressions.Count)
                _arguments[_depth] = operands = new AauValue[expressions.Count];

            for (var index = 0; index < operands.Length; index++)
            {
                AauExpression expression = expressions[index];
                _depth++;
                AauValue result = Evaluate(expression);
                _depth--;

                if (result.Type == AauValueKind.Invalid)
                    return null;

                // SetVar copies the complete Value separately. Function handlers read the member named by their parameter.
                AauValueKind operandType = AauOperationCatalog.ResultType(expression);

                operands[index] = result.Type == operandType
                    ? result
                    : operandType switch
                    {
                        AauValueKind.Integer => new AauValue(result.Integer),
                        AauValueKind.Boolean => new AauValue(result.Boolean),
                        AauValueKind.Float => new AauValue(result.Float),
                        _ => throw new InvalidOperationException($"Cannot read a {result.Type} payload as {operandType}.")
                    };
            }

            return operands;
        }
    }
}