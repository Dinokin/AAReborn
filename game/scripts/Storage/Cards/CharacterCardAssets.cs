using AAReborn.Characters;
using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Class;

namespace AAReborn.Storage.Cards;

internal static class CharacterCardAssets
{
    internal static readonly object PublicationLock = new();

    internal static RosterMember Install(RosterMember member, string directory)
    {
        AauCardMetadata.ValidateCardAssets(member.Appearance, member.EmbeddedAssets);
        byte[] native = member.NativeCard!;
        int nativePreview = RosterCard.PreviewLength(native);
        var nativeChunk = RosterCard.AauChunk(native.AsSpan(0, nativePreview));
        byte[] sourceCardBytes = member.ImportedCardData ?? native;
        int preview = RosterCard.PreviewLength(sourceCardBytes);
        CharacterEmbeddedAsset[] embedded = member.EmbeddedAssets;
        byte[] metadata = sourceCardBytes;
        if (RosterCard.HasEmbeddedAssets(sourceCardBytes))
        {
            embedded = [.. ReadEmbeddedFiles(sourceCardBytes, preview), .. embedded];
            metadata = AauCardMetadata.WithoutEmbeddedAssets(sourceCardBytes);
        }
        lock (PublicationLock)
            InstallFiles(directory, embedded);

        var metadataChunk = RosterCard.AauChunk(metadata.AsSpan(0, preview));
        return member with
        {
            ImportedCardData = nativeChunk.IsEmpty && !metadataChunk.IsEmpty ? metadata : null,
            EmbeddedAssets = []
        };
    }

    internal static void InstallEmbeddedFiles(byte[] card, string directory)
    {
        if (!RosterCard.HasEmbeddedAssets(card))
            return;

        var files = ReadEmbeddedFiles(card, RosterCard.PreviewLength(card));
        lock (PublicationLock)
            InstallFiles(directory, files);
    }

    private static IReadOnlyList<CharacterEmbeddedAsset> ReadEmbeddedFiles(byte[] card, int previewLength)
    {
        var overrides = CardModelOverrides.Read(card, previewLength) ?? throw new InvalidDataException("Could not read embedded AAU assets.");

        return overrides.EmbeddedAssets();
    }

    internal static ClassData InstallClass(ClassData classDetails, string directory)
    {
        var roster = new Dictionary<int, RosterMember>();
        foreach (var entry in classDetails.Roster)
        {
            roster.Add(entry.Key, Install(entry.Value, directory));
        }

        return classDetails with
        {
            Roster = roster
        };
    }

    internal static ComposedCreatorCard BuildCard(CreatorDocument document, string directory, byte[]? existingCard)
    {
        return document.ComposeSavedCard(ReadLooseAsset, CharacterExternalTextures.ReadPackedIris, existingCard);

        byte[]? ReadLooseAsset(string asset)
        {
            return ReadAsset(directory, asset);
        }
    }

    internal static byte[]? ReadAsset(string directory, string relative)
    {
        string path = AssetPath(directory, relative);

        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static void InstallFiles(string directory, IReadOnlyList<CharacterEmbeddedAsset> assets)
    {
        foreach (var asset in assets)
        {
            AssetPath(directory, asset.Path);
        }
        foreach (var asset in assets)
        {
            string path = AssetPath(directory, asset.Path);
            if (File.Exists(path))
            {
                continue;
            }
            string parentDirectory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(parentDirectory);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, asset.Bytes);
                File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }
    }

    internal static string AssetPath(string directory, string relative)
    {
        string normalized = AauCardMetadata.NormalizeAssetPath(relative);
        string resolvedPath = Path.GetFullPath(directory);
        foreach (string part in normalized.Split('/'))
        {
            if (new DirectoryInfo(resolvedPath).LinkTarget is not null)
            {
                throw new InvalidDataException("Character assets cannot use linked folders.");
            }
            string nextPath = Path.Combine(resolvedPath, part);
            if (!OperatingSystem.IsWindows() && Directory.Exists(resolvedPath))
            {
                nextPath = Directory.EnumerateFileSystemEntries(resolvedPath).FirstOrDefault(
                    entry => Path.GetFileName(entry).Equals(part, StringComparison.OrdinalIgnoreCase)) ?? nextPath;
            }
            resolvedPath = nextPath;
        }
        if (new FileInfo(resolvedPath).LinkTarget is not null)
        {
            throw new InvalidDataException("Character assets cannot use linked files.");
        }

        return resolvedPath;
    }
}
