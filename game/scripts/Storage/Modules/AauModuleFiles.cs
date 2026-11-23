namespace AAReborn.Storage.Modules;

internal static class AauModuleFiles
{
    private const int MaximumModuleBytes = 64 * 1024 * 1024;

    internal sealed record LuaFolders(string Companions, string Mods, IReadOnlyList<string> SearchOrder);

    internal sealed record LuaScript(string Path, byte[] Bytes);

    internal static IEnumerable<byte[]> ReadInstalled(string dataDirectory)
    {
        if (dataDirectory.Length == 0)
            yield break;

        foreach (string path in ListPaths(dataDirectory))
            if (ReadFile(path) is { } bytes)
                yield return bytes;
    }

    internal static byte[]? FindInstalled(string dataDirectory, string name)
    {
        if (name.Length == 0 || name is "." or ".." || name.AsSpan().IndexOfAny("/\\:\0") >= 0)
            return null;

        try
        {
            string directory = ModuleDirectory(dataDirectory);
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

    internal static LuaFolders? FindLuaFolders(string dataDirectory)
    {
        string? installation = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dataDirectory));
        if (string.IsNullOrEmpty(installation))
            return null;

        string aaUnlimited = Path.Combine(installation, "AAUnlimited");
        string companions = Path.Combine(dataDirectory, "override", "module-lua");
        string mods = Path.Combine(aaUnlimited, "mod");

        return new(companions, mods, [companions, Path.Combine(aaUnlimited, "lib"), mods, aaUnlimited]);
    }

    internal static IEnumerable<string> ListLuaCandidates(string directory, Func<string, bool>? acceptsContents = null)
    {
        if (!Directory.Exists(directory))
            yield break;

        foreach (string path in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(path);
            string script = Path.Combine(path, "init.lua");
            if (name.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
            {
                script = path;
                name = Path.GetFileNameWithoutExtension(path);
            }

            if (File.Exists(script) && (acceptsContents is null || acceptsContents(File.ReadAllText(script))))
                yield return name;
        }
    }

    internal static LuaScript? ReadLuaScript(LuaFolders folders, string name)
    {
        string[] components = name.Split(['.', '/', '\\']);
        if (components.Any(InvalidComponent))
            return null;

        string relative = Path.Combine(components);
        foreach (string folder in folders.SearchOrder)
        {
            string? script = FindLuaScript(folder, Path.Combine(relative, "init.lua")) ?? FindLuaScript(folder, relative + ".lua");
            if (script is not null)
                return new(script, File.ReadAllBytes(script));
        }

        return null;

        static bool InvalidComponent(string component)
        {
            return string.IsNullOrEmpty(component) || component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || component.Contains(':');
        }
    }

    internal static bool PoseExists(string dataDirectory, string name)
    {
        string[] parts = name.Split(['/', '\\'], StringSplitOptions.None);
        if (dataDirectory.Length == 0 || parts.Any(InvalidComponent))
            return false;

        return File.Exists(Path.Combine(dataDirectory, "..", "AAUnlimited", "poser", "poses", Path.Combine(parts)));

        static bool InvalidComponent(string part)
        {
            return part is "" or "." or ".." || part.Contains(':');
        }
    }

    private static string? FindLuaScript(string folder, string relative)
    {
        string path = Path.Combine(folder, relative);
        if (File.Exists(path))
            return path;

        foreach (string component in relative.Split(Path.DirectorySeparatorChar))
        {
            if (!Directory.Exists(folder))
                return null;

            folder = Directory.EnumerateFileSystemEntries(folder).FirstOrDefault(entry =>
                Path.GetFileName(entry).Equals(component, StringComparison.OrdinalIgnoreCase)) ?? "";
        }

        return File.Exists(folder) ? folder : null;
    }

    private static string[] ListPaths(string dataDirectory)
    {
        try
        {
            var files = Directory.GetFiles(ModuleDirectory(dataDirectory));
            Array.Sort(files, StringComparer.Ordinal);

            return files;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string ModuleDirectory(string dataDirectory)
    {
        return Path.Combine(dataDirectory, "override", "module");
    }

    private static byte[]? ReadFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > MaximumModuleBytes)
                return null;

            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);

            return bytes;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
