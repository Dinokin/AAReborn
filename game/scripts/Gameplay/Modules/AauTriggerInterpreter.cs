using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Modules.Compatibility;

namespace AAReborn.Gameplay.Modules;

internal enum AauBindingFailure
{
    None,
    UndefinedVariable,
    UnknownOperation,
    UnavailableOperation,
    InvalidProgram,
    OriginalEngine,
    Poser,
    Lua
}

internal sealed record AauBindingResult(IReadOnlyList<AauBoundTrigger> Triggers, AauBindingFailure Failure, string Detail);
internal sealed record AauBoundTrigger(AauTrigger Trigger, IDictionary<string, AauValue> Globals, IReadOnlyDictionary<string, int> LocalSlots, IReadOnlyList<AauAction> Instructions);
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
    internal static AauBindingResult Bind(AauModule module, IDictionary<string, AauValue> globals, Func<AauOperationKey, bool> supports)
    {
        var triggers = new List<AauBoundTrigger>(module.Triggers.Count);
        var binder = new Binder(globals, supports);
        var skipped = new List<string>();
        AauBindingFailure failure = AauBindingFailure.None;
        var detail = "";

        foreach (AauTrigger trigger in module.Triggers)
        {
            var slots = new Dictionary<string, int>(StringComparer.Ordinal);

            for (var index = 0; index < trigger.Locals.Count; index++)
                slots.TryAdd(trigger.Locals[index].Name, index);

            binder.Check(trigger, slots);

            switch (binder.Failure)
            {
                case AauBindingFailure.None:
                    triggers.Add(new AauBoundTrigger(trigger, globals, slots, Lower(trigger.Actions)));

                    break;
                case AauBindingFailure.UndefinedVariable:
                    // AA2Unlimited marks just the trigger with the unresolved reference as broken.
                    skipped.Add(binder.Detail);

                    break;
                default:
                    if (binder.Failure > failure)
                    {
                        failure = binder.Failure;
                        detail = binder.Detail;
                    }

                    break;
            }
        }

        if (failure != AauBindingFailure.None)
            return new AauBindingResult([], failure, detail);

        if (triggers.Count == 0 && skipped.Count != 0)
            failure = AauBindingFailure.UndefinedVariable;

        return new AauBindingResult(triggers, failure, string.Join(", ", skipped));
    }

    internal static void Execute(AauBoundTrigger trigger, AauInvocation invocation)
    {
        new Frame(trigger, invocation).Run();
    }

    private sealed class Binder(IDictionary<string, AauValue> globals, Func<AauOperationKey, bool> supports)
    {
        private bool _hasJump;
        private AauAction? _precedingAction;
        private IReadOnlyDictionary<string, int> _slots = null!;
        private AauTrigger _trigger = null!;
        private HashSet<string>? _written;
        internal AauBindingFailure Failure { get; private set; }
        internal string Detail { get; private set; } = "";

        internal void Check(AauTrigger trigger, IReadOnlyDictionary<string, int> slots)
        {
            Failure = AauBindingFailure.None;
            Detail = "";
            _trigger = trigger;
            _slots = slots;
            _precedingAction = null;
            _hasJump = false;
            _written?.Clear();
            InspectControlFlow(trigger.Actions);

            foreach (AauEventBinding binding in trigger.Events)
                CheckOperation(new AauOperationKey(AauOperationKind.Event, AauValueKind.Invalid, binding.Id), binding.Parameters);

            foreach (AauVariable local in trigger.Locals)
            {
                CheckExpression(local.Default);
                CheckType(local.Type, local.Default);
            }

            CheckActions(trigger.Actions);
        }

        private void CheckActions(IReadOnlyList<AauAction> actions)
        {
            AauAction? previous = null;

            foreach (AauAction action in actions)
            {
                _precedingAction = previous;
                CheckOperation(new AauOperationKey(AauOperationKind.Action, AauValueKind.Invalid, action.Id), action.Parameters);
                CheckActions(action.Children);
                previous = action;
            }
        }

        private void CheckExpression(AauExpression expression)
        {
            CheckOperation(new AauOperationKey(AauOperationKind.Expression, expression.Type, expression.Id), expression.Parameters);

            switch ((AauStructuralExpression)expression.Id)
            {
                case AauStructuralExpression.Constant:
                    if (expression.Constant.Type != expression.Type)
                        Reject(AauBindingFailure.InvalidProgram, "Literal type mismatch.");

                    break;
                case AauStructuralExpression.NamedConstant:
                    if (AauOperationCatalog.NamedConstant(expression.Type, expression.Selector).Type == AauValueKind.Invalid)
                        Reject(AauBindingFailure.InvalidProgram, $"Unknown named constant {expression.Type} {expression.Selector}.");

                    break;
                case AauStructuralExpression.Variable:
                    CheckVariable(expression);

                    break;
            }
        }

        private void CheckVariable(AauExpression expression)
        {
            AauValueKind type;

            if (globals.TryGetValue(expression.Variable, out AauValue global))
            {
                type = global.Type;
            }
            else if (_slots.TryGetValue(expression.Variable, out int slot))
            {
                type = _trigger.Locals[slot].Type;
            }
            else
            {
                Reject(AauBindingFailure.UndefinedVariable, expression.Variable);

                return;
            }

            // Native numeric variables share their union payload across all three numeric expression tables.
            if (type != expression.Type && !(AauValue.IsNumeric(type) && AauValue.IsNumeric(expression.Type)))
                Reject(AauBindingFailure.UnavailableOperation, $"Variable {expression.Variable} aliases a native string pointer as a numeric operand.");
        }

        private void CheckOperation(AauOperationKey operation, IReadOnlyList<AauExpression> parameters)
        {
            foreach (AauExpression parameter in parameters)
                CheckExpression(parameter);

            AauValueKind[]? expected = AauOperationCatalog.Parameters(operation);

            if (expected == null)
            {
                Reject(AauBindingFailure.UnknownOperation, operation.ToString());

                return;
            }

            CheckAvailability(operation, parameters);

            if (parameters.Count != expected.Length)
            {
                Reject(AauBindingFailure.InvalidProgram, $"{operation} expects {expected.Length} operands.");

                return;
            }

            if (operation.Kind == AauOperationKind.Action && (AauActionOpcode)operation.Id is AauActionOpcode.Assign or AauActionOpcode.For)
            {
                if (parameters[0].Id != (int)AauStructuralExpression.Variable)
                    Reject(AauBindingFailure.InvalidProgram, "Assignment requires a variable.");

                CheckType(AauOperationCatalog.ResultType(parameters[0]), parameters[1]);

                if ((AauActionOpcode)operation.Id == AauActionOpcode.For)
                {
                    CheckType(AauValueKind.Integer, parameters[0]);
                    CheckType(AauValueKind.Integer, parameters[2]);
                }

                return;
            }

            for (var index = 0; index < expected.Length; index++)
                CheckType(expected[index], parameters[index]);
        }

        private void CheckType(AauValueKind required, AauExpression expression)
        {
            if (required != AauOperationCatalog.ResultType(expression))
                Reject(AauBindingFailure.InvalidProgram, $"Expected {required}, got {expression.Type} expression {expression.Id}.");
        }

        private void CheckAvailability(AauOperationKey operation, IReadOnlyList<AauExpression> parameters)
        {
            switch (operation)
            {
                case (AauOperationKind.Action, _, (int)AauActionOpcode.CallLuaProcedure):
                case (AauOperationKind.Expression, AauValueKind.Integer, (int)AauIntegerOpcode.CallLuaIntFunction):
                    if (parameters is not [var definition] || !SupportsManagedCall(operation, definition) || !supports(operation))
                        Reject(AauBindingFailure.Lua, AauOperationCatalog.Name(operation));

                    return;
                case (AauOperationKind.Expression, AauValueKind.Boolean, (int)AauBooleanOpcode.CallLuaBoolFunction):
                case (AauOperationKind.Expression, AauValueKind.Float, (int)AauFloatOpcode.CallLuaFloatFunction):
                case (AauOperationKind.Expression, AauValueKind.String, (int)AauStringOpcode.CallLuaStringFunction):
                    Reject(AauBindingFailure.Lua, AauOperationCatalog.Name(operation));

                    return;
                case (AauOperationKind.Action, _, (int)AauActionOpcode.SetPose):
                case (AauOperationKind.Expression, AauValueKind.Boolean, (int)AauBooleanOpcode.PoseExists):
                    Reject(AauBindingFailure.Poser, AauOperationCatalog.Name(operation));

                    return;
                case var _ when AauOperationCatalog.OriginalEngineReason(operation) is { } reason:
                    Reject(AauBindingFailure.OriginalEngine, reason);

                    return;
                case (AauOperationKind.Action, _, >= (int)AauActionOpcode.Assign and <= (int)AauActionOpcode.For):
                case (AauOperationKind.Action, _, (int)AauActionOpcode.EndExecution or (int)AauActionOpcode.ConditionalEndExecution):
                case (AauOperationKind.Expression, _, >= (int)AauStructuralExpression.Constant and <= (int)AauStructuralExpression.NamedConstant):
                case (AauOperationKind.Expression, AauValueKind.Boolean, (int)AauBooleanOpcode.And or (int)AauBooleanOpcode.Or):
                    return;
                case (AauOperationKind.Expression, _, _) when AauPrimitiveOperations.Find(operation) != null:
                    return;
                default:
                    if (!supports(operation))
                        Reject(AauBindingFailure.UnavailableOperation, $"{operation}: {AauOperationCatalog.Name(operation)}");

                    return;
            }
        }

        private bool SupportsManagedCall(AauOperationKey operation, AauExpression definition)
        {
            definition = CallHead(definition);

            if (definition is { Type: AauValueKind.String, Id: (int)AauStructuralExpression.Variable } && !globals.ContainsKey(definition.Variable) && _slots.TryGetValue(definition.Variable, out int slot))
            {
                if (!_hasJump && _precedingAction is { Id: (int)AauActionOpcode.Assign, Parameters: [var assigned, var assignment], Children.Count: 0 } && assigned.Variable == definition.Variable)
                    definition = CallHead(assignment);
                else if (_written?.Contains(definition.Variable) != true)
                    definition = CallHead(_trigger.Locals[slot].Default);
            }

            return definition is { Type: AauValueKind.String, Id: (int)AauStructuralExpression.Constant } && AauModuleCompatibility.SupportsCall(operation, definition.Constant.String);
        }

        private static AauExpression CallHead(AauExpression definition)
        {
            while (definition is { Type: AauValueKind.String, Id: (int)AauStringOpcode.AddLuaProcParam, Parameters: [var head, _] })
                definition = head;

            return definition;
        }

        private void InspectControlFlow(IReadOnlyList<AauAction> actions)
        {
            foreach (AauAction action in actions)
            {
                if (action.Id == (int)AauActionOpcode.JumpIf)
                    _hasJump = true;

                if ((AauActionOpcode)action.Id is AauActionOpcode.Assign or AauActionOpcode.For && action.Parameters.Count > 0)
                    (_written ??= new HashSet<string>(StringComparer.Ordinal)).Add(action.Parameters[0].Variable);

                if (action.Children.Count != 0)
                    InspectControlFlow(action.Children);
            }
        }

        private void Reject(AauBindingFailure reason, string detail)
        {
            if (Failure != AauBindingFailure.None && reason <= Failure)
                return;

            Failure = reason;
            Detail = $"{_trigger.Name}: {detail}";
        }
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