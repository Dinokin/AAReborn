using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Models;

namespace AAReborn.AssetLoading;

internal sealed record AssetFile(string Name, byte[] Bytes)
{
    internal bool IsReplacement { get; init; }
}

public partial class Assets
{
    internal IReadOnlyList<string> DataFileNames(string relative)
    {
        return _installation?.DataFileNames(relative) ?? [];
    }

    internal byte[]? ReadDataFile(string relative)
    {
        var bytes = _installation?.ReadDataFile(relative);

        return TrackCreatorRead("loose", "", relative, bytes);
    }

    internal byte[]? ReadGlobalTexture(string name)
    {
        var path = $"override/Global/{name}";

        return ReadDataFile(path);
    }

    internal XxModel ReadModel(byte[] bytes, CardModelOverrides? overrides = null, string modelName = "")
    {
        var model = XxModel.DecodeNative(bytes, modelName);
        if (model.SupportsObjectOverrides && overrides is { HasObjectOverrides: true })
            model = model with { Root = overrides.ApplyObjectOverrides(model.Root) };

        model.ValidateMaterialIndices();
        if (overrides is not null)
            model = overrides.ApplySubmeshRules(model with { Root = overrides.ApplyTransforms(model.Root, modelName) });

        foreach (var name in model.Textures.Keys.ToArray())
            if (ReadGlobalTexture(name) is { } replacement)
                model.Textures[name] = replacement;

        return model;
    }

    private sealed partial class Installation
    {
        public IReadOnlyList<string> DataFileNames(string relative)
        {
            var directory = ResolveLoosePath(_dataDirectory, relative);
            if (directory is null || !Directory.Exists(directory))
                return [];

            return Directory.EnumerateFiles(directory)
                .Select(static path => Path.GetFileName(path))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public byte[]? ReadDataFile(string relative)
        {
            var path = ResolveLoosePath(_dataDirectory, relative);

            return path is null ? null : ReadLoose(path);
        }

        private static string? ResolveLoosePath(string root, string relative)
        {
            var normalized = relative.Replace('\\', '/');
            var parts = normalized.Split('/');
            foreach (var part in parts)
                if (!IsLeaf(part) || part.IndexOfAny(['\0', '*', '?', '"', '<', '>', '|']) >= 0)
                    return null;

            var relativePath = Path.Combine(parts);
            var combined = Path.Combine(root, relativePath);
            if (File.Exists(combined) || Directory.Exists(combined))
                return combined;

            if (OperatingSystem.IsWindows())
                return null;

            var resolvedPath = root;
            foreach (var part in parts)
            {
                if (!Directory.Exists(resolvedPath))
                    return null;

                var match = Directory.EnumerateFileSystemEntries(resolvedPath)
                    .Order(StringComparer.Ordinal)
                    .FirstOrDefault(entry => Path.GetFileName(entry).Equals(part, StringComparison.OrdinalIgnoreCase));

                if (match is null)
                    return null;

                resolvedPath = match;
            }

            return resolvedPath;
        }

        private IEnumerable<string> EnabledSets()
        {
            var directory = ResolveLoosePath(_dataDirectory, "sets");

            return directory is null ? [] : Directory.EnumerateDirectories(directory)
                .Where(static path => Path.GetFileName(path).StartsWith('!'))
                .OrderBy(static path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
        }

        private IEnumerable<string> LooseMemberPacks(string prefix, string name)
        {
            IEnumerable<string> roots = [_dataDirectory, .. EnabledSets()];
            foreach (var root in roots)
            foreach (var directory in Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase))
            {
                var pack = Path.GetFileName(directory);
                if (pack.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && ResolveLoosePath(directory, name) is { } member && File.Exists(member))
                    yield return pack;
            }
        }

        public AudioStream? ReadCustomMusic(string name)
        {
            var stem = Path.GetFileNameWithoutExtension(name);
            var relative = $"CustomBgm/AA2{stem}.wav";
            try
            {
                var bytes = ReadDataFile(relative);

                return Decode(bytes, relative);
            }
            catch (Exception error) when (IsAssetError(error))
            {
                return null;
            }
        }
    }
}
