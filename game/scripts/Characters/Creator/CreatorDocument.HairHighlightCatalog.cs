using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Textures;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Installation;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    internal List<CreatorCatalog.Choice> HairHighlightChoices(string selectedName)
    {
        const string prefix = CardModelOverrides.HairHighlightDirectory + "/";
        IInstallationFiles files = Assets.Files;
        var sources = new SortedDictionary<string, CharacterEmbeddedAsset?>(StringComparer.OrdinalIgnoreCase);

        try
        {
            AddDirectory(CharacterAssetFiles.AssetPath(files.DataDirectory, CardModelOverrides.HairHighlightDirectory), "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Bundled highlights remain available when the installation folder is unreadable.
        }

        foreach (CharacterEmbeddedAsset asset in EmbeddedAssets)
        {
            if (IsHighlightPath(asset.Path))
                sources[asset.Path[prefix.Length..]] = asset;
        }

        if (_importedAssets is not null && (_importedAssets.IsValueCreated || HasMissingPackedHighlight()))
            foreach (CharacterEmbeddedAsset asset in _importedAssets.Value)
            {
                if (IsHighlightPath(asset.Path))
                    sources.TryAdd(asset.Path[prefix.Length..], asset);
            }

        bool missing = selectedName.Length > 0 && sources.TryAdd(selectedName, null);

        var choices = new List<CreatorCatalog.Choice>(sources.Count + 1)
        {
            new(0, "Default")
            {
                IsEmpty = true
            }
        };

        foreach ((string name, CharacterEmbeddedAsset? embedded) in sources)
        {
            bool unavailable = missing && name.Equals(selectedName, StringComparison.OrdinalIgnoreCase);
            string label = HighlightLabel(name);

            choices.Add(new CreatorCatalog.Choice(choices.Count, unavailable ? $"{label} (missing)" : label)
            {
                FileName = name,
                EmbeddedTexture = embedded,
                IsEmpty = unavailable
            });
        }

        return choices;

        void AddDirectory(string directory, string relative)
        {
            foreach (InstallationEntry entry in files.List(directory))
            {
                if (entry.IsLink)
                    continue;

                string name = relative + Path.GetFileName(entry.Path);

                if (entry.IsDirectory)
                    AddDirectory(entry.Path, name + "/");
                else if (CharacterTextureFormat.IsSupported(name))
                    sources.TryAdd(name, null);
            }
        }

        bool HasMissingPackedHighlight()
        {
            if (!RosterCard.HasEmbeddedAssets(ImportedCard) || AauCardMetadata.Read(ImportedCard, RosterCard.PreviewLength(ImportedCard), false) is not { } metadata)
                return false;

            foreach (string path in metadata.Blobs.Keys)
            {
                if (IsHighlightPath(path) && !sources.ContainsKey(path[prefix.Length..]))
                    return true;
            }

            return false;
        }

        static bool IsHighlightPath(string path) => path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && CharacterTextureFormat.IsSupported(path);
    }

    private static string HighlightLabel(string name)
    {
        const string stockPrefix = "Asp00_20_00_00_00";
        string stem = Path.GetFileNameWithoutExtension(name);

        if (stem.Length > stockPrefix.Length && stem.StartsWith(stockPrefix, StringComparison.OrdinalIgnoreCase))
            stem = stem[stockPrefix.Length..].TrimStart('_');

        int slash = name.LastIndexOf('/');

        return slash < 0 ? stem : name[..(slash + 1)] + stem;
    }
}