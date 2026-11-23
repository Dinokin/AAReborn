using AAReborn.Formats.AA2U;

namespace AAReborn.Modules.Compatibility.AA2U.Language;

internal static partial class AauTriggerLanguage
{
    private sealed record LoopJumps
    {
        internal List<int> Breaks { get; } = [];
        internal List<int> Continues { get; } = [];
    }

    private static void LowerActions(IReadOnlyList<AauAction> actions, List<AauAction> instructions, LoopJumps? loop = null)
    {
        var branchEnds = new List<int>();
        foreach (AauAction action in actions)
        {
            switch ((FlowAction)action.Id)
            {
                case FlowAction.If:
                    branchEnds.Clear();
                    goto case FlowAction.ElseIf;
                case FlowAction.ElseIf:
                    LowerBranch(action, instructions, branchEnds);
                    continue;
                case FlowAction.Else:
                    LowerActions(action.Children, instructions);
                    RedirectJumps(instructions, branchEnds, instructions.Count);
                    branchEnds.Clear();
                    continue;
                default:
                    branchEnds.Clear();
                    break;
            }

            switch ((FlowAction)action.Id)
            {
                case FlowAction.Loop:
                    LowerLoop(action, instructions);
                    break;
                case FlowAction.ForLoop:
                    LowerFor(action, instructions);
                    break;
                case FlowAction.BreakIf:
                    AddLoopJump(action, instructions, loop?.Breaks);
                    break;
                case FlowAction.ContinueIf:
                    AddLoopJump(action, instructions, loop?.Continues);
                    break;
                default:
                    instructions.Add(action);
                    LowerActions(action.Children, instructions, loop);
                    break;
            }
        }
    }

    private static void LowerBranch(AauAction action, List<AauAction> instructions, List<int> branchEnds)
    {
        int startJump = AddJump(instructions, new AauCallExpression(AauValueType.Boolean, (int)BooleanExpression.Not, action.Parameters));
        // Native branch children start with fresh state and do not inherit the surrounding loop's jump targets.
        LowerActions(action.Children, instructions);
        int endJump = AddJump(instructions, BooleanLiteral(true));
        RedirectJump(instructions, startJump, instructions.Count);
        RedirectJumps(instructions, branchEnds, instructions.Count);
        branchEnds.Add(endJump);
    }

    private static void LowerLoop(AauAction action, List<AauAction> instructions)
    {
        int loopStart = instructions.Count;
        var loop = new LoopJumps();
        LowerActions(action.Children, instructions, loop);
        if (instructions.Count == loopStart)
            return;

        int repeat = AddJump(instructions, new AauCallExpression(AauValueType.Boolean, (int)BooleanExpression.Not, [BooleanLiteral(false)]));
        RedirectJump(instructions, repeat, loopStart);
        RedirectJumps(instructions, loop.Continues, loopStart);
        RedirectJumps(instructions, loop.Breaks, instructions.Count);
    }

    private static void LowerFor(AauAction action, List<AauAction> instructions)
    {
        CheckArgumentCount(AauOperationCatalog.Action(action.Id)!, action.Parameters.Count);
        AauExpression counter = action.Parameters[0];
        instructions.Add(new((int)FlowAction.SetVariable, [counter, action.Parameters[1]], []));
        int head = AddJump(instructions, new AauCallExpression(AauValueType.Boolean, (int)BooleanExpression.IntegerGreaterOrEqual, [counter, action.Parameters[2]]));

        var loop = new LoopJumps();
        LowerActions(action.Children, instructions, loop);

        int increment = instructions.Count;
        var next = new AauCallExpression(AauValueType.Integer, IntegerAdd, [counter, IntegerLiteral(1)]);
        instructions.Add(new((int)FlowAction.SetVariable, [counter, next], []));
        int repeat = AddJump(instructions, BooleanLiteral(true));
        RedirectJump(instructions, repeat, head);
        RedirectJump(instructions, head, instructions.Count);
        RedirectJumps(instructions, loop.Continues, increment);
        RedirectJumps(instructions, loop.Breaks, instructions.Count);
    }

    private static void AddLoopJump(AauAction action, List<AauAction> instructions, List<int>? jumps)
    {
        if (jumps is null)
            return;

        CheckArgumentCount(AauOperationCatalog.Action(action.Id)!, action.Parameters.Count);
        jumps.Add(AddJump(instructions, action.Parameters[0]));
    }

    private static int AddJump(List<AauAction> instructions, AauExpression condition)
    {
        int index = instructions.Count;
        instructions.Add(new((int)FlowAction.ConditionalJump, [IntegerLiteral(0), condition], []));

        return index;
    }

    private static void RedirectJumps(List<AauAction> instructions, List<int> jumps, int target)
    {
        foreach (int jump in jumps)
            RedirectJump(instructions, jump, target);
    }

    private static void RedirectJump(List<AauAction> instructions, int jumpIndex, int target)
    {
        AauAction jump = instructions[jumpIndex];
        instructions[jumpIndex] = jump with
        {
            Parameters = [IntegerLiteral(target - jumpIndex - 1), jump.Parameters[1]]
        };
    }

    private static AauLiteralExpression BooleanLiteral(bool boolean)
    {
        return new(AauValueType.Boolean, new AauValue(boolean));
    }

    private static AauLiteralExpression IntegerLiteral(int integer)
    {
        return new(AauValueType.Integer, new AauValue(integer));
    }
}
