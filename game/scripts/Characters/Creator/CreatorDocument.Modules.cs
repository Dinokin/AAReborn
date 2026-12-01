using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private Lazy<AauModuleCardData>? _importedPrograms;
    private AauModuleCardData? _editedPrograms;

    internal AauModuleCardData Programs => _editedPrograms ?? _importedPrograms?.Value ?? AauModuleCardData.Empty;

    internal void AddModule(AauModule module)
    {
        var current = Programs;
        if (current.Modules.Any(AlreadyAttached))
            throw new InvalidDataException($"This card already has {module.Name}.");

        var globals = current.Globals.ToList();
        var initial = new Dictionary<string, AauValue>(StringComparer.Ordinal);
        foreach (var global in globals)
            initial.TryAdd(global.Name, global.InitialValue);

        foreach (var global in module.Globals)
            if (initial.TryAdd(global.Name, global.InitialValue))
                globals.Add(global);

        var binding = AauTriggerInterpreter.Bind(module, initial, AauModuleSession.SupportsOperation);
        switch (binding.Failure)
        {
            case AauBindingFailure.None:
            case AauBindingFailure.UndefinedVariable:
                break;
            case AauBindingFailure.Poser:
                throw new InvalidDataException($"{module.Name} requires Poser.");
            case AauBindingFailure.Lua:
                throw new InvalidDataException($"{module.Name} requires the Lua function {binding.Detail}.");
            default:
                throw new InvalidDataException($"{module.Name} uses an unsupported AA2Unlimited operation. {binding.Detail}");
        }

        _editedPrograms = current with { Modules = [.. current.Modules, module], Globals = globals };

        bool AlreadyAttached(AauModule attached)
        {
            return attached.Name.Equals(module.Name, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal void RemoveModule(int index)
    {
        var current = Programs;
        var modules = current.Modules.ToList();
        modules.RemoveAt(index);
        // AA2Unlimited keeps card globals when an attachment is removed.
        _editedPrograms = current with { Modules = modules };
    }

    internal void SetModuleVariables(IReadOnlyList<AauGlobal> edits)
    {
        var current = Programs;
        var globals = current.Globals.ToList();
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int index = 0; index < globals.Count; index++)
            positions.TryAdd(globals[index].Name, index);

        foreach (var edit in edits)
        {
            if (!positions.TryGetValue(edit.Name, out int index))
            {
                positions.Add(edit.Name, globals.Count);
                globals.Add(edit);
                continue;
            }

            if (globals[index].Type != edit.Type)
                throw new InvalidDataException($"Invalid value for {edit.Name}.");

            globals[index] = edit;
        }

        if (!globals.SequenceEqual(current.Globals))
            _editedPrograms = current with { Globals = globals };
    }

    internal bool HasSamePrograms(CreatorDocument other)
    {
        if (ReferenceEquals(_editedPrograms, other._editedPrograms))
            return true;

        return Programs.Modules.SequenceEqual(other.Programs.Modules) && Programs.Globals.SequenceEqual(other.Programs.Globals);
    }
}
