public partial class Assets
{
    internal IReadOnlyList<string> AppearanceFileNames(string relative)
    {
        return _installation?.AppearanceFileNames(relative) ?? [];
    }

    internal IReadOnlyList<string> AppearanceDirectoryNames(string relative)
    {
        return _installation?.AppearanceDirectoryNames(relative) ?? [];
    }

    private sealed partial class Installation
    {
        public IReadOnlyList<string> AppearanceFileNames(string relative)
        {
            string? directory = ResolveLoosePath(_data, relative);
            if (directory is null || !Directory.Exists(directory))
            {
                return [];
            }

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            return Directory.EnumerateFiles(directory, "*", options)
                .Select(
                    path => Path.GetRelativePath(directory, path).Replace('\\', '/'))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public IReadOnlyList<string> AppearanceDirectoryNames(string relative)
        {
            string? directory = ResolveLoosePath(_data, relative);
            if (directory is null || !Directory.Exists(directory))
            {
                return [];
            }

            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            return Directory.EnumerateDirectories(directory, "*", options)
                .Select(
                    path => Path.GetRelativePath(directory, path).Replace('\\', '/'))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }
}
