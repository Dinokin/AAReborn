using AAReborn.Characters.Appearance;
using AAReborn.Formats.AA2U;
using AAReborn.Storage.Modules;

namespace AAReborn.Modules.Compatibility.AA2U;

internal static partial class AauModuleLibrary
{
    internal static IReadOnlyList<AauModule> List(string dataDirectory)
    {
        var modules = new List<AauModule>();
        foreach (byte[] bytes in AauModuleFiles.ReadInstalled(dataDirectory))
            if (ReadModule(bytes) is { } module)
                modules.Add(module);

        return modules;
    }

    internal static AauCardPrograms Resolve(AauCardPrograms card, string dataDirectory)
    {
        if (card.Modules.Count == 0 || dataDirectory.Length == 0)
            return card;

        var modules = new List<AauModule>(card.Modules.Count);
        var globals = new List<AauGlobal>(card.Globals);
        var names = globals.Select(global => global.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var embedded in card.Modules)
        {
            var installed = AauModuleFiles.FindInstalled(dataDirectory, embedded.Name) is { } bytes ? ReadModule(bytes) : null;
            modules.Add(installed ?? embedded);
            if (installed is null)
                continue;

            foreach (var global in installed.Globals)
                if (names.Add(global.Name))
                    globals.Add(global);
        }

        return card with
        {
            Modules = modules,
            Globals = globals
        };
    }

    private static AauModule? ReadModule(byte[] bytes)
    {
        try
        {
            return AauModuleFormat.Read(bytes);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
