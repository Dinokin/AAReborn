using AAReborn.Characters.Appearance;
using AAReborn.Formats.AA2U;

namespace AAReborn.Modules.Compatibility.AA2U;

internal static partial class AauModuleLibrary
{
    private const int MaximumModuleBytes = 64 * 1024 * 1024;

    internal static IReadOnlyList<AauModule> List(string dataDirectory)
    {
        if (dataDirectory.Length == 0)
            return [];

        try
        {
            var modules = new List<AauModule>();
            foreach (string path in Directory.EnumerateFiles(ModuleDirectory(dataDirectory)).Order(StringComparer.Ordinal))
            {
                if (ReadFile(path) is { } module)
                    modules.Add(module);
            }

            return modules;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static AauCardPrograms Resolve(AauCardPrograms card, string dataDirectory)
    {
        if (card.Modules.Count == 0 || dataDirectory.Length == 0)
            return card;

        string directory = ModuleDirectory(dataDirectory);
        var modules = new List<AauModule>(card.Modules.Count);
        var globals = new List<AauGlobal>(card.Globals);
        var names = globals.Select(global => global.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var embedded in card.Modules)
        {
            var installed = FindInstalled(directory, embedded.Name);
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

    private static string ModuleDirectory(string dataDirectory)
    {
        return Path.Combine(dataDirectory, "override", "module");
    }

    private static AauModule? FindInstalled(string directory, string name)
    {
        if (name.Length == 0 || name is "." or ".." || name.AsSpan().IndexOfAny("/\\:\0") >= 0)
            return null;

        try
        {
            string path = Path.Combine(directory, name);
            if (OperatingSystem.IsWindows() || File.Exists(path))
                return ReadFile(path);

            string? equivalent = Directory.EnumerateFiles(directory)
                .Where(filename => StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(filename), name))
                .Order(StringComparer.Ordinal)
                .FirstOrDefault();

            return equivalent is null ? null : ReadFile(equivalent);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static AauModule? ReadFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > MaximumModuleBytes)
                return null;

            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);

            return AauModuleFormat.Read(bytes);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
