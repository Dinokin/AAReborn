using System.Globalization;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Modules.Triggers;
using Invocation = AAReborn.Gameplay.Modules.AauModuleSession.Invocation;
using ModuleMember = AAReborn.Gameplay.Modules.AauModuleSession.ModuleMember;

namespace AAReborn.Gameplay.Modules.Compatibility;

internal sealed partial class AauModuleCompatibility(GameSession game, IReadOnlyDictionary<int, ModuleMember> members, Dictionary<string, AauStoredValue> classStorage, Func<int, int> currentRoom)
{
    private static readonly Dictionary<string, Action<AauModuleCompatibility, Invocation, string[]>> Procedures = new(StringComparer.Ordinal)
    {
        {
            "storeRelationshipPoints", static (compatibility, _, arguments) => compatibility.StoreRelationshipSnapshot(arguments, RelationshipSnapshotScope.Target)
        },
        {
            "loadRelationshipPoints", static (compatibility, invocation, arguments) => compatibility.LoadRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.Target)
        },
        {
            "storeOutgoingRelationshipPoints", static (compatibility, _, arguments) => compatibility.StoreRelationshipSnapshot(arguments, RelationshipSnapshotScope.Outgoing)
        },
        {
            "loadOutgoingRelationshipPoints", static (compatibility, invocation, arguments) => compatibility.LoadRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.Outgoing)
        },
        {
            "loadOutgoingRelationshipPointsIndividual", static (compatibility, invocation, arguments) => compatibility.LoadRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.OutgoingTarget)
        },
        {
            "flushOutgoingIndividualDump", static (compatibility, _, arguments) => compatibility.FlushOutgoingRelationshipSnapshot(arguments)
        },
        {
            "storeAllRelationshipPoints", static (compatibility, _, arguments) => compatibility.StoreRelationshipSnapshot(arguments, RelationshipSnapshotScope.BothDirections)
        },
        {
            "loadAllRelationshipPoints", static (compatibility, invocation, arguments) => compatibility.LoadRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.BothDirections)
        },
        {
            "storeAllHStats", static (compatibility, _, arguments) => compatibility.StoreEncounterSnapshot(arguments)
        },
        {
            "loadAllHStats", static (compatibility, _, arguments) => compatibility.LoadEncounterSnapshot(arguments)
        },
        {
            "gatherAlibiReport", static (compatibility, invocation, arguments) => compatibility.GatherInvestigationReport(invocation, arguments, InvestigationReportKind.Alibi)
        },
        {
            "gatherIntrigueReport", static (compatibility, invocation, arguments) => compatibility.GatherInvestigationReport(invocation, arguments, InvestigationReportKind.Intrigue)
        },
        {
            "gatherTriviaReport", static (compatibility, invocation, arguments) => compatibility.GatherInvestigationReport(invocation, arguments, InvestigationReportKind.Trivia)
        },
        {
            "printAlibiReport", static (compatibility, _, arguments) => compatibility.PrintInvestigationReport(arguments, InvestigationReportKind.Alibi)
        },
        {
            "printIntrigueReport", static (compatibility, _, arguments) => compatibility.PrintInvestigationReport(arguments, InvestigationReportKind.Intrigue)
        },
        {
            "printTriviaReport", static (compatibility, _, arguments) => compatibility.PrintInvestigationReport(arguments, InvestigationReportKind.Trivia)
        },
        {
            "closeCase", static (compatibility, invocation, arguments) => compatibility.CloseInvestigationFromCall(invocation, arguments)
        }
    };

    private static readonly Dictionary<string, Func<AauModuleCompatibility, string[], int>> IntegerFunctions = new(StringComparer.Ordinal)
    {
        {
            "countStudentsInRoom", static (compatibility, arguments) => compatibility.CountRoomStudents(arguments)
        },
        {
            "skinwalkerCountSkinwalkersInRoom", static (compatibility, arguments) => compatibility.CountRoomStudents(arguments, "Skinwalker")
        }
    };

    private readonly Dictionary<string, AauStoredValue> _classStorage = classStorage;
    private readonly Func<int, int> _currentRoom = currentRoom;

    private readonly GameSession _game = game;
    private readonly IReadOnlyDictionary<int, ModuleMember> _members = members;

    internal static bool SupportsCall(AauOperationKey operation, string definition)
    {
        string name = SupplementalName(definition);

        return operation switch
        {
            (AauOperationKind.Action, _, (int)AauActionOpcode.CallLuaProcedure) => Procedures.ContainsKey(name),
            (AauOperationKind.Expression, AauValueKind.Integer, (int)AauIntegerOpcode.CallLuaIntFunction) => IntegerFunctions.ContainsKey(name),
            _ => false
        };
    }

    private static string SupplementalName(string definition)
    {
        int separator = definition.IndexOf('\n');

        return separator < 0 ? definition : definition[..separator];
    }

    private static string[] SupplementalArguments(string definition, int nameLength) => definition.Length == nameLength ? [] : definition[(nameLength + 1)..].Split('\n');

    internal void InvokeProcedure(Invocation invocation, string definition)
    {
        string name = SupplementalName(definition);

        if (Procedures.TryGetValue(name, out Action<AauModuleCompatibility, Invocation, string[]>? execute))
            execute(this, invocation, SupplementalArguments(definition, name.Length));
    }

    internal AauValue InvokeInteger(string definition)
    {
        string name = SupplementalName(definition);

        return new AauValue(IntegerFunctions.TryGetValue(name, out Func<AauModuleCompatibility, string[], int>? evaluate) ? evaluate(this, SupplementalArguments(definition, name.Length)) : 0);
    }

    private static int? SupplementalInteger(string[] arguments, int index) => index < arguments.Length && int.TryParse(arguments[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;

    private int CountRoomStudents(string[] arguments, string? flag = null)
    {
        if (SupplementalInteger(arguments, 0) is not int room || room < 0)
            return 0;

        var count = 0;

        // DEVIATION: the installed companion has no room-count callbacks; now count active seats in the room, optionally filtered by a card flag. Reason: follow the trigger's witness calculation.
        foreach ((int seat, ModuleMember member) in _members)
        {
            if (_currentRoom(seat) == room && (flag is null || member.Storage.GetValueOrDefault(flag) is { Type: AauValueKind.Boolean, Boolean: true }))
                count++;
        }

        return count;
    }

    private string? SnapshotTargetKey(int seat) => _game.ModuleMemberAt(seat) is { } card ? FormattableString.Invariant($"{seat} {card.Given} {card.Family}") : null;
}