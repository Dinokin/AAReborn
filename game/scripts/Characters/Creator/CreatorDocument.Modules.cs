using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Modules;
using AAReborn.Gameplay.Modules.Triggers;
using AAReborn.Storage.Modules;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private AauModuleCardData? _editedPrograms;
    private Lazy<AauModuleCardData>? _importedPrograms;

    internal AauModuleCardData Programs => _editedPrograms ?? _importedPrograms?.Value ?? AauModuleCardData.Empty;

    internal ModuleVariables EditableModuleVariables(int index, string directory)
    {
        AauModuleCardData programs = Programs;
        AauModule embedded = programs.Modules[index];
        AauModule module = AauModuleFiles.Find(directory, embedded.Name) ?? embedded;
        var stored = new Dictionary<string, AauGlobal>(programs.Globals.Count, StringComparer.Ordinal);
        var names = new HashSet<string>(module.Globals.Count, StringComparer.Ordinal);
        var editable = new List<AauGlobal>(module.Globals.Count);

        foreach (AauGlobal global in programs.Globals)
            stored.TryAdd(global.Name, global);

        foreach (AauGlobal declaration in module.Globals)
        {
            if (!names.Add(declaration.Name))
                continue;

            AauGlobal global = stored.GetValueOrDefault(declaration.Name, declaration);

            if (global.Type is AauValueKind.Integer or AauValueKind.Float or AauValueKind.Boolean or AauValueKind.String)
                editable.Add(global);
        }

        return new ModuleVariables(module.Name, editable);
    }

    internal void AddModule(AauModule module)
    {
        AauModuleCardData current = Programs;

        if (current.Modules.Any(AlreadyAttached))
            throw new InvalidDataException($"This card already has {module.Name}.");

        var globals = current.Globals.ToList();
        var initial = new Dictionary<string, AauValue>(StringComparer.Ordinal);

        foreach (AauGlobal global in globals)
            initial.TryAdd(global.Name, global.InitialValue);

        foreach (AauGlobal global in module.Globals)
        {
            if (initial.TryAdd(global.Name, global.InitialValue))
                globals.Add(global);
        }

        AauBindingResult binding = AauTriggerInterpreter.Bind(module, initial, AauModuleSession.SupportsOperation);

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

        _editedPrograms = current with
        {
            Modules =
            [
                .. current.Modules,
                module
            ],
            Globals = globals
        };

        bool AlreadyAttached(AauModule attached) => attached.Name.Equals(module.Name, StringComparison.OrdinalIgnoreCase);
    }

    internal void RemoveModule(int index)
    {
        AauModuleCardData current = Programs;
        var modules = current.Modules.ToList();
        modules.RemoveAt(index);

        // AA2Unlimited keeps card globals when an attachment is removed.
        _editedPrograms = current with
        {
            Modules = modules
        };
    }

    internal void SetModuleVariable(AauGlobal edit)
    {
        AauModuleCardData current = Programs;

        for (var index = 0; index < current.Globals.Count; index++)
        {
            AauGlobal stored = current.Globals[index];

            if (stored.Name != edit.Name)
                continue;

            if (stored.Type != edit.Type)
                throw new InvalidDataException($"Invalid value for {edit.Name}.");

            AauGlobal[] globals = current.Globals.ToArray();
            globals[index] = edit;

            _editedPrograms = current with
            {
                Globals = globals
            };

            return;
        }

        _editedPrograms = current with
        {
            Globals =
            [
                .. current.Globals,
                edit
            ]
        };
    }

    private bool HasSamePrograms(CreatorDocument other)
    {
        if (ReferenceEquals(_editedPrograms, other._editedPrograms))
            return true;

        return Programs.Modules.SequenceEqual(other.Programs.Modules) && Programs.Globals.SequenceEqual(other.Programs.Globals);
    }

    internal readonly record struct ModuleVariables(string Name, List<AauGlobal> Globals);
}