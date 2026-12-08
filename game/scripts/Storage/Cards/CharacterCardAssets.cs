using AAReborn.Characters;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Cards;

internal static class CharacterCardAssets
{
    internal static readonly object PublicationLock = new();

    internal static RosterMember Install(RosterMember member, string directory)
    {
        AauCardMetadata.ValidateCardAssets(member.EmbeddedAssets);
        byte[] native = member.NativeCard!;
        int nativePreview = RosterCard.PreviewLength(native);
        var nativeChunk = RosterCard.AauChunk(native.AsSpan(0, nativePreview));
        byte[] sourceCardBytes = member.ImportedCardData ?? native;
        bool usesNativeCard = ReferenceEquals(sourceCardBytes, native);
        int preview = usesNativeCard ? nativePreview : RosterCard.PreviewLength(sourceCardBytes);
        CharacterEmbeddedAsset[] embedded = member.EmbeddedAssets;
        byte[] metadata = sourceCardBytes;
        if (RosterCard.HasEmbeddedAssets(sourceCardBytes))
        {
            var parsed = AauCardMetadata.Read(sourceCardBytes, preview) ?? throw new InvalidDataException("Could not read embedded AAU assets.");
            embedded = [.. new CardModelOverrides(parsed).EmbeddedAssets(), .. embedded];
            metadata = parsed.WithoutEmbeddedAssets(sourceCardBytes);
        }
        lock (PublicationLock)
            InstallFiles(directory, embedded);

        bool retainMetadata = !usesNativeCard && nativeChunk.IsEmpty && !RosterCard.AauChunk(metadata.AsSpan(0, preview)).IsEmpty;
        return member with
        {
            ImportedCardData = retainMetadata ? metadata : null,
            EmbeddedAssets = []
        };
    }

    internal static void InstallEmbeddedFiles(byte[] card, string directory)
    {
        if (!RosterCard.HasEmbeddedAssets(card))
            return;

        var overrides = CardModelOverrides.Read(card, RosterCard.PreviewLength(card)) ?? throw new InvalidDataException("Could not read embedded AAU assets.");
        var files = overrides.EmbeddedAssets();
        lock (PublicationLock)
            InstallFiles(directory, files);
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

    internal static ComposedCreatorCard BuildCard(CreatorDocument document, string directory, byte[]? existingCard, bool packImportedCard = false)
    {
        return document.ComposeSavedCard(ReadLooseAsset, CharacterExternalTextures.ReadPackedIris, existingCard, packImportedCard);

        byte[]? ReadLooseAsset(string asset)
        {
            return ReadAsset(directory, asset);
        }
    }

    internal static byte[]? ReadAsset(string directory, string relative)
    {
        string path = AssetPath(directory, relative);

        return Assets.Files.FileExists(path) ? Assets.Files.ReadAllBytes(path) : null;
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
            if (Assets.Files.FileExists(path))
            {
                continue;
            }
            string parentDirectory = Path.GetDirectoryName(path)!;
            Assets.Files.CreateDirectory(parentDirectory);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Assets.Files.WriteNewFile(temporary, asset.Bytes);
                Assets.Files.MoveFile(temporary, path);
            }
            finally
            {
                Assets.Files.TryDeleteFile(temporary);
            }
        }
    }

    internal static string AssetPath(string directory, string relative)
    {
        string normalized = AauCardMetadata.NormalizeAssetPath(relative);
        string resolvedPath = directory;
        foreach (string part in normalized.Split('/'))
        {
            if (Assets.Files.IsLink(resolvedPath))
            {
                throw new InvalidDataException("Character assets cannot use linked folders.");
            }
            string nextPath = Path.Combine(resolvedPath, part);
            if (!OperatingSystem.IsWindows() && Assets.Files.DirectoryExists(resolvedPath))
            {
                nextPath = Assets.Files.List(resolvedPath).Select(entry => entry.Path).FirstOrDefault(
                    entry => Path.GetFileName(entry).Equals(part, StringComparison.OrdinalIgnoreCase)) ?? nextPath;
            }
            resolvedPath = nextPath;
        }
        if (Assets.Files.IsLink(resolvedPath))
        {
            throw new InvalidDataException("Character assets cannot use linked files.");
        }

        return resolvedPath;
    }
}
