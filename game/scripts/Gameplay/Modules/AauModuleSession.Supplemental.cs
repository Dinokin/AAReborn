using System.Globalization;
using AAReborn.Formats.AA2U;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private static void AddSupplementalOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.CallLuaProcedure, InvokeSupplementalProcedure);
        operations.Expression(AauIntegerOpcode.CallLuaIntFunction, InvokeSupplementalInteger);
        AddRelationshipSnapshotCalls(operations);
        AddEncounterSnapshotCalls(operations);
        AddInvestigationCalls(operations);
        operations.IntegerFunctions.Add("countStudentsInRoom", static (invocation, arguments) => CountRoomStudents(invocation, arguments));
        operations.IntegerFunctions.Add("skinwalkerCountSkinwalkersInRoom", static (invocation, arguments) => CountRoomStudents(invocation, arguments, "Skinwalker"));
    }

    internal static bool SupportsSupplementalCall(AauOperationKey operation, string definition)
    {
        string name = SupplementalName(definition);

        return operation switch
        {
            (AauOperationKind.Action, _, (int)AauActionOpcode.CallLuaProcedure) => Catalog.Procedures.ContainsKey(name),
            (AauOperationKind.Expression, AauValueKind.Integer, (int)AauIntegerOpcode.CallLuaIntFunction) => Catalog.IntegerFunctions.ContainsKey(name),
            _ => false
        };
    }

    private static string SupplementalName(string definition)
    {
        int separator = definition.IndexOf('\n');

        return separator < 0 ? definition : definition[..separator];
    }

    private static string[] SupplementalArguments(string definition, int nameLength)
    {
        return definition.Length == nameLength ? [] : definition[(nameLength + 1)..].Split('\n');
    }

    private static void InvokeSupplementalProcedure(Invocation invocation, AauValue[] operands)
    {
        string name = SupplementalName(operands[0].String);
        if (Catalog.Procedures.TryGetValue(name, out var execute))
            execute(invocation, SupplementalArguments(operands[0].String, name.Length));
    }

    private static AauValue InvokeSupplementalInteger(Invocation invocation, AauValue[] operands)
    {
        string name = SupplementalName(operands[0].String);

        return new(Catalog.IntegerFunctions.TryGetValue(name, out var evaluate) ? evaluate(invocation, SupplementalArguments(operands[0].String, name.Length)) : 0);
    }

    private static int? SupplementalInteger(string[] arguments, int index)
    {
        return index < arguments.Length && int.TryParse(arguments[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
    }

    private static int CountRoomStudents(Invocation invocation, string[] arguments, string? flag = null)
    {
        if (SupplementalInteger(arguments, 0) is not int room || room < 0)
            return 0;

        var session = invocation.Session;
        int count = 0;
        // DEVIATION: the installed companion has no room-count callbacks; now count active seats in the room, optionally filtered by a card flag. Reason: follow the trigger's witness calculation.
        foreach (var (seat, member) in session._members)
            if (session.CurrentRoom(seat) == room && (flag is null || member.Storage.GetValueOrDefault(flag) is { Type: AauValueKind.Boolean, Boolean: true }))
                count++;

        return count;
    }
}
