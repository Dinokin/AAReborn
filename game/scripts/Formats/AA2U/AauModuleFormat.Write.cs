namespace AAReborn.Formats.AA2U;

internal static partial class AauModuleFormat
{
    internal static void WriteModules(BinaryWriter writer, IReadOnlyList<AauModule> modules)
    {
        WriteList(writer, modules, WriteModule);
    }

    internal static void WriteGlobals(BinaryWriter writer, IReadOnlyList<AauGlobal> globals)
    {
        WriteList(writer, globals, WriteGlobal);
    }

    internal static void WriteAtoms(BinaryWriter writer, IReadOnlyDictionary<string, AauValue> atoms)
    {
        writer.Write(atoms.Count);
        foreach (var atom in atoms.OrderBy(atom => atom.Key, StringComparer.Ordinal))
        {
            WriteText(writer, atom.Key);
            WriteValue(writer, atom.Value);
        }
    }

    internal static void WriteModule(BinaryWriter writer, AauModule module)
    {
        WriteText(writer, module.Name);
        WriteText(writer, module.Description);
        WriteList(writer, module.Triggers, WriteTrigger);
        WriteGlobals(writer, module.Globals);
        WriteList(writer, module.Dependencies, WriteText);
    }

    private static void WriteTrigger(BinaryWriter writer, AauTrigger trigger)
    {
        WriteText(writer, trigger.Name);
        WriteList(writer, trigger.Events, WriteEvent);
        WriteList(writer, trigger.Locals, WriteVariable);
        WriteList(writer, trigger.Actions, WriteAction);
    }

    private static void WriteEvent(BinaryWriter writer, AauEvent triggerEvent)
    {
        writer.Write(triggerEvent.Id);
        WriteList(writer, triggerEvent.Parameters, WriteExpression);
    }

    private static void WriteAction(BinaryWriter writer, AauAction action)
    {
        writer.Write(action.Id);
        WriteList(writer, action.Parameters, WriteExpression);
        WriteList(writer, action.Children, WriteAction);
    }

    private static void WriteVariable(BinaryWriter writer, AauVariable variable)
    {
        writer.Write((int)variable.Type);
        WriteText(writer, variable.Name);
        WriteExpression(writer, variable.Default);
    }

    private static void WriteGlobal(BinaryWriter writer, AauGlobal global)
    {
        writer.Write((int)global.Type);
        WriteText(writer, global.Name);
        WriteValue(writer, global.Default);
        WriteValue(writer, global.Current);
        writer.Write(global.Initialized);
    }

    private static void WriteExpression(BinaryWriter writer, AauExpression expression)
    {
        // DEVIATION: original saves the resolved type and named constant ID; now saves the input selectors. Reason: preserve the meaning and bytes of installed bundle records.
        writer.Write((int)expression.Type);
        writer.Write(expression.Id);
        switch (expression)
        {
            case AauLiteralExpression literal:
                WriteValue(writer, literal.Constant);
                break;
            case AauVariableExpression variable:
                WriteText(writer, variable.Name);
                break;
            case AauNamedConstantExpression named:
                writer.Write(named.ConstantId);
                break;
            case AauCallExpression call:
                WriteList(writer, call.Parameters, WriteExpression);
                break;
            default:
                throw new InvalidDataException($"Invalid AA2U expression {expression.Type}/{expression.Id}.");
        }
    }

    private static void WriteValue(BinaryWriter writer, AauValue scalar)
    {
        writer.Write((int)scalar.Type);
        switch (scalar.Type)
        {
            case AauValueType.Invalid:
                return;
            case AauValueType.Integer:
                writer.Write(scalar.Integer);
                break;
            case AauValueType.Boolean:
                writer.Write(scalar.Boolean);
                break;
            case AauValueType.Float:
                writer.Write(scalar.Float);
                break;
            case AauValueType.String:
                WriteText(writer, scalar.String);
                break;
            default:
                throw new InvalidDataException($"Invalid AA2U scalar type {scalar.Type}.");
        }
    }

    private static void WriteText(BinaryWriter writer, string text)
    {
        writer.Write(text.Length);
        foreach (char character in text)
            writer.Write((ushort)character);
    }

    private static void WriteList<T>(BinaryWriter writer, IReadOnlyList<T> items, Action<BinaryWriter, T> writeItem)
    {
        writer.Write(items.Count);
        foreach (T item in items)
            writeItem(writer, item);
    }
}
