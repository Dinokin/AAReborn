using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Cards;

namespace AAReborn.Characters.Creator;

internal static class SkinDecalCatalog
{
    private const string OverridePrefix = "override/";

    internal static string[] Sources(CreatorDocument document)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = Assets.Files;
        try
        {
            if (files.DirectoryExists(files.DataDirectory))
            {
                string directory = CharacterCardAssets.AssetPath(files.DataDirectory, OverridePrefix + SkinDecal.Directory);
                if (!files.DirectoryExists(directory))
                    files.CreateDirectory(directory);
                AddDirectory(directory, SkinDecal.Directory);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Cards can carry decals even when the loose decal directory is inaccessible.
        }

        byte[] card = document.ImportedCard;
        if (RosterCard.HasEmbeddedAssets(card) && AauCardMetadata.Read(card, RosterCard.PreviewLength(card), loadAssets: false) is { } metadata)
            foreach (string path in metadata.Blobs.Keys)
                AddEmbedded(path);
        foreach (var asset in document.EmbeddedAssets)
            AddEmbedded(asset.Path);

        string[] ordered = [.. sources];
        Array.Sort(ordered, StringComparer.OrdinalIgnoreCase);

        return ordered;

        void AddDirectory(string directory, string relative)
        {
            foreach (var entry in files.List(directory))
            {
                if (entry.IsLink)
                    continue;

                string path = relative + "/" + Path.GetFileName(entry.Path);
                if (entry.IsDirectory)
                    AddDirectory(entry.Path, path);
                else if (SkinDecal.IsSource(path))
                    sources.Add(path);
            }
        }

        void AddEmbedded(string path)
        {
            path = path.Replace('\\', '/');
            if (!path.StartsWith(OverridePrefix + SkinDecal.Directory + "/", StringComparison.OrdinalIgnoreCase))
                return;

            string source = path[OverridePrefix.Length..];
            if (SkinDecal.IsSource(source))
                sources.Add(source);
        }
    }

    internal static byte[]? Read(string source, CardModelOverrides? overrides)
    {
        string path = OverridePrefix + source;
        if (InstallationPath(path) is not null && Assets.Instance?.ReadDataFile(path) is { } loose)
            return loose;

        return overrides?.ReadEmbeddedAsset(path);
    }

    internal static string? InstallationPath(string path)
    {
        try
        {
            return CharacterCardAssets.AssetPath(Assets.DataDirectory, path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }
}
