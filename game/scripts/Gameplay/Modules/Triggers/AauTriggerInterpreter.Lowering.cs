using AAReborn.Formats.AA2U;

namespace AAReborn.Gameplay.Modules.Triggers;

internal static partial class AauTriggerInterpreter
{
    private static List<AauAction> Lower(IReadOnlyList<AauAction> actions)
    {
        var instructions = new List<AauAction>();
        Append(actions, null);

        return instructions;

        void Append(IReadOnlyList<AauAction> siblings, LoopBranches? loop)
        {
            var conditionalExits = new List<int>();

            foreach (AauAction action in siblings)
            {
                var opcode = (AauActionOpcode)action.Id;

                if (opcode is not (AauActionOpcode.ElseIf or AauActionOpcode.Else))
                {
                    RedirectAll(conditionalExits, instructions.Count);
                    conditionalExits.Clear();
                }

                switch (opcode)
                {
                    case AauActionOpcode.If:
                    case AauActionOpcode.ElseIf:
                        int header = Branch(Function(AauValueKind.Boolean, (int)AauBooleanOpcode.BoolNot, action.Parameters));
                        // Native lowering starts a new scope here. A break inside an if does not target the surrounding loop.
                        Append(action.Children, null);
                        int exit = Branch(Literal(true));
                        Redirect(header, instructions.Count);
                        conditionalExits.Add(exit);

                        break;
                    case AauActionOpcode.Else:
                        Append(action.Children, null);
                        RedirectAll(conditionalExits, instructions.Count);
                        conditionalExits.Clear();

                        break;
                    case AauActionOpcode.Loop:
                        AppendLoop(action);

                        break;
                    case AauActionOpcode.For:
                        AppendFor(action);

                        break;
                    case AauActionOpcode.BreakIf:
                        loop?.Breaks.Add(Branch(action.Parameters[0]));

                        break;
                    case AauActionOpcode.ContinueIf:
                        loop?.Continues.Add(Branch(action.Parameters[0]));

                        break;
                    default:
                        instructions.Add(action);
                        Append(action.Children, loop);

                        break;
                }
            }

            RedirectAll(conditionalExits, instructions.Count);
        }

        void AppendLoop(AauAction action)
        {
            var branches = new LoopBranches();
            int head = instructions.Count;
            Append(action.Children, branches);

            if (head == instructions.Count)
                return;

            int back = Branch(Function(AauValueKind.Boolean, (int)AauBooleanOpcode.BoolNot, [Literal(false)]));
            Redirect(back, head);
            RedirectAll(branches.Continues, head);
            RedirectAll(branches.Breaks, instructions.Count);
        }

        void AppendFor(AauAction action)
        {
            AauExpression variable = action.Parameters[0];
            EmitAssign(variable, action.Parameters[1]);

            int head = Branch(Function(AauValueKind.Boolean, (int)AauBooleanOpcode.GreaterEqualsIntegers, [
                variable,
                action.Parameters[2]
            ]));

            var branches = new LoopBranches();
            Append(action.Children, branches);
            RedirectAll(branches.Continues, instructions.Count);

            EmitAssign(variable, Function(AauValueKind.Integer, (int)AauIntegerOpcode.AddIntegers, [
                variable,
                Literal(1)
            ]));

            int back = Branch(Literal(true));
            Redirect(back, head);
            Redirect(head, instructions.Count);
            RedirectAll(branches.Breaks, instructions.Count);
        }

        void EmitAssign(AauExpression variable, AauExpression right)
        {
            instructions.Add(new AauAction((int)AauActionOpcode.Assign, [
                variable,
                right
            ], []));
        }

        int Branch(AauExpression condition)
        {
            instructions.Add(new AauAction((int)AauActionOpcode.JumpIf, [
                Literal(0),
                condition
            ], []));

            return instructions.Count - 1;
        }

        void Redirect(int branch, int destination)
        {
            instructions[branch] = instructions[branch] with
            {
                Parameters =
                [
                    Literal(destination - branch - 1),
                    instructions[branch].Parameters[1]
                ]
            };
        }

        void RedirectAll(List<int> branches, int destination)
        {
            foreach (int branch in branches)
                Redirect(branch, destination);
        }
    }

    private static AauExpression Function(AauValueKind type, int id, IReadOnlyList<AauExpression> parameters) => new(type, id)
    {
        Parameters = parameters
    };

    private static AauExpression Literal(int integer) => new(AauValueKind.Integer, (int)AauStructuralExpression.Constant)
    {
        Constant = new AauValue(integer)
    };

    private static AauExpression Literal(bool boolean) => new(AauValueKind.Boolean, (int)AauStructuralExpression.Constant)
    {
        Constant = new AauValue(boolean)
    };

    private sealed class LoopBranches
    {
        internal List<int> Breaks { get; } = [];
        internal List<int> Continues { get; } = [];
    }
}