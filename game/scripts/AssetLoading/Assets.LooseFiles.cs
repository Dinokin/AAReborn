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

    internal byte[]? ReadDataFile(string relative, bool optional = false) => ReportIfMissing(_installation?.ReadDataFile(relative), relative, optional: optional);

    internal byte[]? ReadSharedDataFile(string relative) => _installation?.ReadDataFile(relative, true);

    internal byte[]? ReadGlobalTexture(string name)
    {
        var path = $"override/Global/{name}";

        return ReadSharedDataFile(path);
    }

    internal XxModel ReadModel(byte[] bytes, CardModelOverrides? overrides = null, string modelName = "", bool skipTextures = false)
    {
        var model = XxModel.DecodeNative(bytes, modelName, ReadGlobalTexture, skipTextures);

        if (model.SupportsObjectOverrides && overrides is { HasObjectOverrides: true })
            model = model with
            {
                Root = overrides.ApplyObjectOverrides(model.Root)
            };

        model.ValidateMaterialIndices();

        if (overrides is not null)
        {
            model = model with
            {
                Root = overrides.ApplyTransforms(model.Root, modelName)
            };

            overrides.ApplySubmeshRules(model);
        }

        return model;
    }

    private sealed partial class Installation
    {
        private volatile SetListing? _setListing;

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

        public byte[]? ReadDataFile(string relative, bool shareBytes = false)
        {
            string? path = ResolveLoosePath(DataPath, relative);

            byte[]? bytes = path is null ? null : ReadLoose(path, shareBytes: shareBytes);
            Recording?.RecordData(relative, bytes);

            return bytes;
        }

        private string? ResolveLoosePath(string root, string relative)
        {
            string normalized = relative.Replace('\\', '/');
            string[] parts = normalized.Split('/');

            foreach (string part in parts)
            {
                if (!IsLeaf(part) || InvalidLooseName(part))
                    return null;
            }

            return ResolveLoosePath(root, parts.AsSpan());
        }

        private static bool InvalidLooseName(string name) => name.AsSpan().IndexOfAny("\0*?\"<>|") >= 0;

        private string? ResolveLoosePath(string root, ReadOnlySpan<string> parts)
        {
            if (Files is AndroidInstallationFiles android)
                return android.ResolveLoosePath(root, parts);

            string combined = parts.Length switch
            {
                1 => Path.Combine(root, parts[0]),
                2 => Path.Combine(root, parts[0], parts[1]),
                _ => Path.Combine(root, Path.Combine(parts))
            };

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

        private string[] EnabledSets()
        {
            string? directory = ResolveLoosePath(DataPath, "sets");

            if (directory is null)
            {
                _setListing = null;

                return [];
            }

            IReadOnlyList<InstallationEntry>? snapshot = Files is AndroidInstallationFiles ? Files.List(directory) : null;
            DateTime modified = snapshot is null ? Files.ModifiedUtc(directory) : default;

            if (_setListing is { } current && current.Directory == directory && current.Modified == modified && ReferenceEquals(current.Snapshot, snapshot) && (snapshot is not null || modified > DateTime.UnixEpoch))
                return current.Roots;

            string[] roots = (snapshot ?? Files.List(directory)).Where(IsEnabled).Select(static entry => entry.Path).OrderBy(static path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase).ToArray();
            _setListing = new SetListing(directory, modified, snapshot, roots);

            return roots;

            static bool IsEnabled(InstallationEntry entry) => entry.IsDirectory && Path.GetFileName(entry.Path).StartsWith('!');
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

        private sealed record SetListing(string Directory, DateTime Modified, IReadOnlyList<InstallationEntry>? Snapshot, string[] Roots);
    }
}