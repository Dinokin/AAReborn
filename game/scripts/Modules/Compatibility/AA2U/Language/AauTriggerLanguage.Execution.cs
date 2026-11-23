using AAReborn.Formats.AA2U;

namespace AAReborn.Modules.Compatibility.AA2U.Language;

internal static partial class AauTriggerLanguage
{
    private sealed class Invocation(string triggerName, AauValue[] globals, AauValue[] locals, AauInvocationCallbacks callbacks)
    {
        // DEVIATION: original sets its expression-count limit to INT_MAX; now caps combined instructions and expressions. Reason: a card can otherwise stall the Godot UI with an endless loop.
        private const int MaximumOperations = 100_000;
        private int _remainingOperations = MaximumOperations;

        internal void Execute(Operand[] localDefaults, Instruction[] instructions)
        {
            for (int index = 0; index < locals.Length; index++)
            {
                locals[index] = Evaluate(localDefaults[index]);
                if (locals[index].Type == AauValueType.Invalid)
                    return;
            }

            for (int index = 0; (uint)index < (uint)instructions.Length; index++)
            {
                SpendOperation();
                Instruction instruction = instructions[index];
                if (instruction.Id == (int)FlowAction.SetVariable)
                {
                    Assign((Variable)instruction.Arguments[0], Evaluate(instruction.Arguments[1]));
                    continue;
                }

                AauValue[]? arguments = EvaluateArguments(instruction.Arguments);
                if (arguments is null)
                    continue;

                switch ((FlowAction)instruction.Id)
                {
                    case FlowAction.ConditionalJump:
                        if (arguments[1].Boolean)
                            index = unchecked(index + arguments[0].Integer);

                        break;
                    case FlowAction.End:
                        return;
                    case FlowAction.EndIf:
                        if (arguments[0].Boolean)
                            return;

                        break;
                    default:
                        callbacks.Action(instruction.Id, arguments);
                        break;
                }
            }
        }

        private void Assign(Variable target, AauValue assigned)
        {
            if (target.Global)
                globals[target.Slot] = assigned;
            else if (assigned.Type != AauValueType.Invalid)
                locals[target.Slot] = assigned;
        }

        private AauValue Evaluate(Operand operand)
        {
            SpendOperation();

            return operand switch
            {
                Immediate immediate => immediate.Constant,
                Variable variable => variable.Global ? globals[variable.Slot] : locals[variable.Slot],
                Function function => EvaluateFunction(function),
                _ => throw new InvalidDataException("Invalid bound AA2U expression.")
            };
        }

        private AauValue EvaluateFunction(Function function)
        {
            if (function.LookupType == AauValueType.Boolean && IsShortCircuit(function.Id))
                return EvaluateShortCircuit(function);

            AauValue[]? arguments = EvaluateArguments(function.Arguments);
            if (arguments is null)
                return default;

            return callbacks.Expression(function.LookupType, function.Id, arguments);
        }

        private AauValue EvaluateShortCircuit(Function function)
        {
            bool stopOn = function.Id == (int)BooleanExpression.Or;
            foreach (Operand argument in function.Arguments)
            {
                AauValue evaluated = Evaluate(argument);
                // DEVIATION: original reads the uninitialized bool union member for an invalid operand; now propagates invalid. Reason: an invalid operand has no defined truth value.
                if (evaluated.Type == AauValueType.Invalid)
                    return default;

                if (evaluated.Boolean == stopOn)
                    return new(stopOn);
            }

            return new(!stopOn);
        }

        private AauValue[]? EvaluateArguments(Operand[] operands)
        {
            if (operands.Length == 0)
                return [];

            var arguments = new AauValue[operands.Length];
            for (int index = 0; index < arguments.Length; index++)
            {
                AauValue argument = Evaluate(operands[index]);
                if (argument.Type == AauValueType.Invalid)
                    return null;

                arguments[index] = operands[index].Type switch
                {
                    AauValueType.Integer when argument.Type == AauValueType.Float => new(BitConverter.SingleToInt32Bits(argument.Float)),
                    AauValueType.Float when argument.Type == AauValueType.Integer => new(BitConverter.Int32BitsToSingle(argument.Integer)),
                    _ => argument
                };
            }

            return arguments;
        }

        private void SpendOperation()
        {
            if (--_remainingOperations < 0)
                throw new InvalidDataException($"AA2U trigger '{triggerName}' exceeded its {MaximumOperations} operation limit.");
        }
    }
}
