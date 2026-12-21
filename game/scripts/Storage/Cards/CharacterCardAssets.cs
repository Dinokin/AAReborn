using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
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
        ReadOnlySpan<byte> nativeChunk = RosterCard.AauChunk(native.AsSpan(0, nativePreview));
        byte[] sourceCardBytes = member.ImportedCardData ?? native;
        bool usesNativeCard = ReferenceEquals(sourceCardBytes, native);
        int preview = usesNativeCard ? nativePreview : RosterCard.PreviewLength(sourceCardBytes);
        AauCardMetadata? packed = null;
        byte[] metadata = sourceCardBytes;

        if (RosterCard.HasEmbeddedAssets(sourceCardBytes))
        {
            packed = ReadPackedAssets(sourceCardBytes, preview);
            metadata = packed.WithoutEmbeddedAssets(sourceCardBytes);
        }

        lock (PublicationLock)
        {
            InstallFiles(directory, packed, member.EmbeddedAssets);
        }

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

        AauCardMetadata packed = ReadPackedAssets(card, RosterCard.PreviewLength(card));

        lock (PublicationLock)
        {
            InstallFiles(directory, packed, []);
        }
    }

    internal static ClassData InstallClass(ClassData classDetails, string directory)
    {
        var roster = new Dictionary<int, RosterMember>();

        foreach (KeyValuePair<int, RosterMember> entry in classDetails.Roster)
            roster.Add(entry.Key, Install(entry.Value, directory));

        return classDetails with
        {
            Roster = roster
        };
    }

    internal static ComposedCreatorCard BuildCard(CreatorDocument document, string directory, byte[]? existingCard, bool packImportedCard = false)
    {
        return document.ComposeSavedCard(ReadLooseAsset, CharacterExternalTextures.ReadPackedIris, existingCard, packImportedCard);

        byte[]? ReadLooseAsset(string asset) => ReadAsset(directory, asset);
    }

    internal static byte[]? ReadAsset(string directory, string relative)
    {
        string path = AssetPath(directory, relative);

        return Assets.Files.FileExists(path) ? Assets.Files.ReadAllBytes(path) : null;
    }

    private static AauCardMetadata ReadPackedAssets(byte[] card, int preview)
    {
        AauCardMetadata packed = AauCardMetadata.Read(card, preview) ?? throw new InvalidDataException("Could not read embedded AAU assets.");

        if (packed.HasInlineAssets)
            throw new InvalidDataException("Legacy inline character assets are not supported for extraction.");

        return packed;
    }

    private static void InstallFiles(string directory, AauCardMetadata? packed, CharacterEmbeddedAsset[] assets)
    {
        Dictionary<string, Dictionary<string, string>>? folders = OperatingSystem.IsWindows() ? null : new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        if (packed is not null)
            foreach (AauCardMetadata.Blob blob in packed.Blobs.Values)
                AssetPath(directory, blob.Path, folders);

        foreach (CharacterEmbeddedAsset asset in assets)
            AssetPath(directory, asset.Path, folders);

        folders?.Clear();

        if (packed?.DecodedAssets is { Length: > 0 } decoded)
            foreach (AauCardMetadata.Blob blob in packed.Blobs.Values)
                InstallFile(AssetPath(directory, blob.Path, folders), decoded.AsSpan(blob.DecodedOffset, blob.Length));

        foreach (CharacterEmbeddedAsset asset in assets)
            InstallFile(AssetPath(directory, asset.Path, folders), asset.Bytes);
    }

    private static void InstallFile(string path, ReadOnlySpan<byte> bytes)
    {
        if (Assets.Files.FileExists(path))
            return;

        string parentDirectory = Path.GetDirectoryName(path)!;
        Assets.Files.CreateDirectory(parentDirectory);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            Assets.Files.WriteNewFile(temporary, bytes);
            Assets.Files.MoveFile(temporary, path);
        }
        finally
        {
            Assets.Files.TryDeleteFile(temporary);
        }
    }

    internal static string AssetPath(string directory, string relative, Dictionary<string, Dictionary<string, string>>? folders = null)
    {
        string normalized = AauCardMetadata.NormalizeAssetPath(relative);
        string resolvedPath = directory;

        foreach (string part in normalized.Split('/'))
        {
            if (Assets.Files.IsLink(resolvedPath))
                throw new InvalidDataException("Character assets cannot use linked folders.");

            string nextPath = Path.Combine(resolvedPath, part);

            if (folders is not null)
            {
                if (!folders.TryGetValue(resolvedPath, out Dictionary<string, string>? children))
                {
                    children = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                    if (Assets.Files.DirectoryExists(resolvedPath))
                        foreach (InstallationEntry entry in Assets.Files.List(resolvedPath))
                            children.TryAdd(Path.GetFileName(entry.Path), entry.Path);

                    folders.Add(resolvedPath, children);
                }

                if (!children.TryAdd(part, nextPath))
                    nextPath = children[part];
            }
            else if (!OperatingSystem.IsWindows() && Assets.Files.DirectoryExists(resolvedPath))
            {
                foreach (InstallationEntry entry in Assets.Files.List(resolvedPath))
                {
                    if (!Path.GetFileName(entry.Path).Equals(part, StringComparison.OrdinalIgnoreCase))
                        continue;

                    nextPath = entry.Path;

                    break;
                }
            }

            resolvedPath = nextPath;
        }

        if (Assets.Files.IsLink(resolvedPath))
            throw new InvalidDataException("Character assets cannot use linked files.");

        return resolvedPath;
    }
}