using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Models;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.AssetLoading;

internal sealed record AssetFile(string Name, byte[] Bytes)
{
    internal bool IsReplacement { get; init; }
}

public partial class Assets
{
    internal IEnumerable<string> DataFileNames(string relative) => _installation?.DataFileNames(relative) ?? [];

    internal byte[]? ReadDataFile(string relative, bool optional = false)
    {
        byte[]? bytes = ReportIfMissing(_installation?.ReadDataFile(relative), relative, optional: optional);

        return TrackCreatorRead("loose", "", relative, bytes);
    }

    internal byte[]? ReadGlobalTexture(string name)
    {
        var path = $"override/Global/{name}";

        return ReadDataFile(path, true);
    }

    internal XxModel ReadModel(byte[] bytes, CardModelOverrides? overrides = null, string modelName = "")
    {
        var model = XxModel.DecodeNative(bytes, modelName);

        if (model.SupportsObjectOverrides && overrides is { HasObjectOverrides: true })
            model = model with { Root = overrides.ApplyObjectOverrides(model.Root) };

        model.ValidateMaterialIndices();

        if (overrides is not null)
        {
            model = model with { Root = overrides.ApplyTransforms(model.Root, modelName) };
            overrides.ApplySubmeshRules(model);
        }

        foreach (string name in model.Textures.Keys)
        {
            if (ReadGlobalTexture(name) is { } replacement)
                model.Textures[name] = replacement;
        }

        return model;
    }

    private sealed partial class Installation
    {
        public IEnumerable<string> MemberNames(string packPrefix)
        {
            IEnumerable<string> roots = [DataPath, .. EnabledSets()];

            foreach (string root in roots)
            {
                foreach (string directory in Files.DirectoriesIn(root))
                {
                    if (Path.GetFileName(directory).StartsWith(packPrefix, StringComparison.OrdinalIgnoreCase))
                        foreach (string path in Files.FilesIn(directory))
                            yield return Path.GetFileName(path);
                }
            }

            foreach (string name in PackedMemberNames(packPrefix, false))
                yield return name;
        }

        public IEnumerable<string> PackedMemberNames(string packPrefix, bool exact)
        {
            foreach (string name in _packed.MemberNames(packPrefix, exact))
                yield return name;

            foreach (string name in _retail.MemberNames(packPrefix, exact))
                yield return name;
        }

        public IEnumerable<string> DataFileNames(string relative)
        {
            string? directory = ResolveLoosePath(DataPath, relative);

            if (directory is null || !Files.DirectoryExists(directory))
                return [];

            return Files.FilesIn(directory).Select(static path => Path.GetFileName(path));
        }

        public byte[]? ReadDataFile(string relative)
        {
            string? path = ResolveLoosePath(DataPath, relative);

            return path is null ? null : ReadLoose(path);
        }

        private string? ResolveLoosePath(string root, string relative)
        {
            string normalized = relative.Replace('\\', '/');
            string[] parts = normalized.Split('/');

            foreach (string part in parts)
            {
                if (!IsLeaf(part) || part.AsSpan().IndexOfAny("\0*?\"<>|") >= 0)
                    return null;
            }

            if (Files is AndroidInstallationFiles android)
                return android.ResolveLoosePath(root, parts);

            string relativePath = Path.Combine(parts);
            string combined = Path.Combine(root, relativePath);

            if (Files.FileExists(combined) || Files.DirectoryExists(combined))
                return combined;

            if (OperatingSystem.IsWindows())
                return null;

            string resolvedPath = root;

            foreach (string part in parts)
            {
                if (!Files.DirectoryExists(resolvedPath))
                    return null;

                string? match = Files.List(resolvedPath).Select(entry => entry.Path).FindPathByName(part);

                if (match is null)
                    return null;

                resolvedPath = match;
            }

            return resolvedPath;
        }

        private IEnumerable<string> EnabledSets()
        {
            string? directory = ResolveLoosePath(DataPath, "sets");

            return directory is null ? [] : Files.DirectoriesIn(directory).Where(static path => Path.GetFileName(path).StartsWith('!')).OrderBy(static path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
        }

        private IEnumerable<string> LooseMemberPacks(string prefix, string name)
        {
            IEnumerable<string> roots = [DataPath, .. EnabledSets()];

            foreach (string root in roots)
            {
                foreach (string directory in Files.DirectoriesIn(root).Order(StringComparer.OrdinalIgnoreCase))
                {
                    string pack = Path.GetFileName(directory);

                    if (pack.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && ResolveLoosePath(directory, name) is { } member && Files.FileExists(member))
                        yield return pack;
                }
            }
        }

        public AudioStream? ReadCustomMusic(string name)
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            var relative = $"CustomBgm/AA2{stem}.wav";

            try
            {
                byte[]? bytes = ReadDataFile(relative);

                return Decode(bytes, relative);
            }
            catch (Exception error) when (IsAssetError(error))
            {
                return null;
            }
        }
    }
}