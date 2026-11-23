using AAReborn.Characters.Appearance;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    internal AauCardPrograms AauPrograms()
    {
        return ImportedCard.Length > 0 && MatchesAauModuleCardGender(ImportedCard)
            ? AauModuleFormat.ReadPrograms(ImportedCard)
            : new();
    }

    internal void AddAauModule(AauModule module)
    {
        byte[] card = ImportedCard.Length == 0 ? ToMember().NativeCard! : ImportedCard;
        if (!MatchesAauModuleCardGender(card))
            throw new InvalidDataException("The imported card's gender differs from the current character.");

        var programs = AauModuleFormat.ReadPrograms(card);
        if (programs.Error is { } error)
            throw new InvalidDataException(error);

        var globals = new List<AauGlobal>(programs.Globals);
        var names = programs.Globals.Select(global => global.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var global in module.Globals)
        {
            if (names.Add(global.Name))
                globals.Add(global);
        }

        // Program tags do not change the imported appearance.
        _importedCard = AauModuleFormat.WriteAttachments(card, globals, [.. programs.Modules, module]);
    }

    internal void SetAauGlobals(IReadOnlyList<AauGlobal> edits)
    {
        var programs = AauPrograms();
        if (programs.Error is { } error)
            throw new InvalidDataException(error);

        var globals = new List<AauGlobal>(programs.Globals);
        foreach (var edit in edits)
        {
            int index = globals.FindIndex(global => global.Name == edit.Name);
            if (index < 0)
                globals.Add(edit);
            else
                globals[index] = edit;
        }

        _importedCard = AauModuleFormat.WriteCardGlobals(ImportedCard, globals);
    }

    internal void RemoveAauModule(int index)
    {
        var programs = AauPrograms();
        if (index < 0 || index >= programs.Modules.Count)
            return;

        var modules = new List<AauModule>(programs.Modules);
        modules.RemoveAt(index);
        _importedCard = AauModuleFormat.WriteAttachments(ImportedCard, programs.Globals, modules);
    }

    private bool MatchesAauModuleCardGender(byte[] card)
    {
        return RosterCard.CardGender(card) == Gender;
    }
}
