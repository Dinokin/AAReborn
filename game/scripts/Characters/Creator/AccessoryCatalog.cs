using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using System.Globalization;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Installation;

namespace AAReborn.Characters.Creator;

internal static class AccessoryCatalog
{
    private const string MeshDirectory = "override/meshes";
    private const string AccessoryDirectory = MeshDirectory + "/accessories";
    private const string GlassesPack = "jg2e01_00_00";
    private const string GlassesRegistry = "jg2e01_";
    private const string HeadwearPack = "jg2e02_03_215tmh";
    private const string PackedDirectory = AccessoryDirectory + "/archives/";

    private static readonly StringComparer SourceOrder = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
    internal readonly record struct ArchiveModel(string Pack, string Member, string Bone, string Anchor, string Label);

    internal static string[] GetSources(CreatorDocument document)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddInstalledSources(sources);
        AddArchive(GlassesPack, Assets.Instance.PackedMemberNames(GlassesRegistry, exact: false));
        AddArchive(HeadwearPack, Assets.Instance.PackedMemberNames(HeadwearPack));
        byte[] card = document.ImportedCard;
        if (RosterCard.HasEmbeddedAssets(card) && AauCardMetadata.Read(card, RosterCard.PreviewLength(card), loadAssets: false) is { } metadata)
        {
            foreach (string path in metadata.Blobs.Keys)
                if (IsSupportedSource(path))
                    sources.Add(path.Replace('\\', '/'));
        }
        foreach (var asset in document.EmbeddedAssets)
            if (IsSupportedSource(asset.Path))
                sources.Add(asset.Path.Replace('\\', '/'));

        string[] ordered = [.. sources];
        Array.Sort(ordered, SourceOrder);

        return ordered;

        void AddArchive(string pack, IEnumerable<string> members)
        {
            foreach (string member in members)
                if (Identify(pack, member) is { } model)
                    sources.Add(PackedDirectory + pack + "/" + model.Member);
        }
    }

    internal static ArchiveModel? ArchiveSource(string source)
    {
        source = source.Replace('\\', '/');
        if (!source.StartsWith(PackedDirectory, StringComparison.OrdinalIgnoreCase))
            return null;

        int separator = source.IndexOf('/', PackedDirectory.Length);
        return separator < 0 ? null : Identify(source[PackedDirectory.Length..separator], source[(separator + 1)..]);
    }

    private static ArchiveModel? Identify(string pack, string member)
    {
        bool glasses = pack.Equals(GlassesPack, StringComparison.OrdinalIgnoreCase);
        if (!glasses && !pack.Equals(HeadwearPack, StringComparison.OrdinalIgnoreCase))
            return null;

        string prefix = glasses ? "AS00_3" : "AS00_23_215_";
        string suffix = glasses ? "_00_00.xx" : ".xx";
        if (member.Length <= prefix.Length + suffix.Length || !member.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !member.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            return null;

        var digits = member.AsSpan(prefix.Length, member.Length - prefix.Length - suffix.Length);
        if (digits.ContainsAnyExceptInRange('0', '9') || !int.TryParse(digits, out int number) || number == int.MaxValue)
            return null;

        string canonical = string.Concat(prefix, digits, suffix);
        return glasses ? new(pack, canonical, "AS00_N_megane", "AS00_N_megane", $"Glasses {number + 1}") : new(pack, canonical, "a01_J_Neck_03", "AS00_N_kami", $"Headwear {number:D2}");
    }

    internal static byte[]? ReadArchive(ArchiveModel model, CardModelOverrides? overrides)
    {
        return CharacterModel.ReadModelBytes(model.Pack, model.Member, model.Pack.Equals(GlassesPack, StringComparison.OrdinalIgnoreCase) ? GlassesRegistry : null, overrides);
    }

    internal static string Label(string source)
    {
        return ArchiveSource(source)?.Label ?? Path.GetFileNameWithoutExtension(source);
    }

    private static void AddInstalledSources(HashSet<string> sources)
    {
        var files = Assets.Files;
        try
        {
            if (!files.DirectoryExists(files.DataDirectory))
                return;

            string meshDirectory = CharacterCardAssets.AssetPath(files.DataDirectory, MeshDirectory);
            try
            {
                string directory = CharacterCardAssets.AssetPath(files.DataDirectory, AccessoryDirectory);
                if (!files.DirectoryExists(directory))
                    files.CreateDirectory(directory);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Existing meshes and card assets can still be used on a read-only installation.
            }

            AddDirectory(meshDirectory, MeshDirectory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // The installation mesh folder can be unavailable or linked.
        }

        void AddDirectory(string directory, string relative)
        {
            IReadOnlyList<InstallationEntry> entries;
            try
            {
                entries = files.List(directory);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return;
            }

            foreach (var entry in entries)
            {
                if (entry.IsLink)
                    continue;

                string path = relative + "/" + Path.GetFileName(entry.Path);
                if (entry.IsDirectory)
                    AddDirectory(entry.Path, path);
                else if (IsSupportedSource(path))
                    sources.Add(path);
            }
        }
    }

    internal static bool IsSupportedSource(string source)
    {
        string path = source.Replace('\\', '/');
        if (path.Length > AauCardMetadata.MaximumTextCharacters || !path.StartsWith(MeshDirectory + "/", StringComparison.OrdinalIgnoreCase))
            return false;

        var extension = Path.GetExtension(path.AsSpan());
        if (!extension.Equals(".xxo", StringComparison.OrdinalIgnoreCase))
        {
            if (!path.StartsWith(AccessoryDirectory + "/", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!extension.Equals(".xx", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".glb", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        try
        {
            AauCardMetadata.NormalizeAssetPath(path);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}
