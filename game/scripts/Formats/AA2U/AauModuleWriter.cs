namespace AAReborn.Formats.AA2U;

internal sealed class AauModuleWriter(BinaryWriter writer)
{
    internal void WriteModules(IReadOnlyList<AauModule> modules)
    {
        WriteList(modules, WriteModule);
    }

    internal void WriteGlobals(IReadOnlyList<AauGlobal> globals)
    {
        WriteList(globals, WriteGlobal);
    }

    private void WriteModule(AauModule module)
    {
        WriteText(module.Name);
        WriteText(module.Description);
        WriteList(module.Triggers, WriteTrigger);
        WriteGlobals(module.Globals);
        WriteList(module.Dependencies, WriteText);
    }

    private void WriteTrigger(AauTrigger trigger)
    {
        WriteText(trigger.Name);
        WriteList(trigger.Events, WriteEvent);
        WriteList(trigger.Locals, WriteVariable);
        WriteList(trigger.Actions, WriteAction);
    }

    private void WriteEvent(AauEventBinding binding)
    {
        writer.Write(binding.Id);
        WriteList(binding.Parameters, WriteExpression);
    }

    private void WriteVariable(AauVariable variable)
    {
        writer.Write((int)variable.Type);
        WriteText(variable.Name);
        WriteExpression(variable.Default);
    }

    private void WriteGlobal(AauGlobal global)
    {
        writer.Write((int)global.Type);
        WriteText(global.Name);
        WriteValue(global.Default);
        WriteValue(global.Current);
        writer.Write(global.Initialized);
    }

    private void WriteAction(AauAction action)
    {
        writer.Write(action.Id);
        WriteList(action.Parameters, WriteExpression);
        WriteList(action.Children, WriteAction);
    }

    private void WriteExpression(AauExpression expression)
    {
        writer.Write((int)expression.Type);
        writer.Write(expression.Id);

        switch ((AauStructuralExpression)expression.Id)
        {
            case AauStructuralExpression.Constant:
                WriteValue(expression.Constant);

                break;
            case AauStructuralExpression.Variable:
                WriteText(expression.Variable);

                break;
            case AauStructuralExpression.NamedConstant:
                writer.Write(expression.Selector);

                break;
            default:
                WriteList(expression.Parameters, WriteExpression);

                break;
        }
    }

    private void WriteValue(AauValue stored)
    {
        writer.Write((int)stored.Type);

        switch (stored.Type)
        {
            case AauValueKind.Invalid:
                break;
            case AauValueKind.Integer:
            case AauValueKind.Float:
                writer.Write(stored.Integer);

                break;
            case AauValueKind.Boolean:
                writer.Write(stored.Boolean);

                break;
            case AauValueKind.String:
                WriteText(stored.String);

                break;
            default:
                throw new InvalidDataException("Unknown AA2Unlimited value type.");
        }
    }

    private void WriteText(string text)
    {
        writer.Write(text.Length);

        foreach (char codeUnit in text)
            writer.Write((ushort)codeUnit);
    }

    private void WriteList<T>(IReadOnlyList<T> entries, Action<T> write)
    {
        writer.Write(entries.Count);

        foreach (T entry in entries)
            write(entry);
    }
}