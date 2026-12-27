using System.Runtime.InteropServices;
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

    internal static string OverrideRoot => Path.Combine(Assets.Files.DataDirectory, "override");

    internal static string OverrideFolder(string target)
    {
        IInstallationFiles files = Assets.Files;
        string root = OverrideRoot;

        try
        {
            if (!files.DirectoryExists(root))
                files.CreateDirectory(root);

            if (target.Length > 0)
            {
                string parent = Path.GetDirectoryName(AssetPath(files.DataDirectory, "override/" + target))!;

                if (files.DirectoryExists(parent))
                    return parent;
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return root;
        }

        return root;
    }

    internal static IEnumerable<InstallationEntry> ListOverrides(string folder)
    {
        IInstallationFiles files = Assets.Files;

        return files.List(folder).Where(Visible).OrderByDescending(static entry => entry.IsDirectory).ThenBy(static entry => entry.Path, StringComparer.OrdinalIgnoreCase);

        bool Visible(InstallationEntry entry) => !entry.IsHidden && !files.IsLink(entry.Path);
    }

    internal static RosterMember Install(RosterMember member, string directory)
    {
        byte[] native = member.NativeCard!;
        byte[] sourceCardBytes = member.ImportedCardData ?? native;
        bool usesNativeCard = ReferenceEquals(sourceCardBytes, native);
        bool hasPackedAssets = RosterCard.HasEmbeddedAssets(sourceCardBytes);

        if (member.ImportedCardData is null && member.EmbeddedAssets.Length == 0 && !hasPackedAssets)
            return member;

        int nativePreview = RosterCard.PreviewLength(native);
        ReadOnlySpan<byte> nativeChunk = RosterCard.AauChunk(native.AsSpan(0, nativePreview));
        int preview = usesNativeCard ? nativePreview : RosterCard.PreviewLength(sourceCardBytes);
        AauCardMetadata? packed = null;
        byte[] metadata = sourceCardBytes;

        if (hasPackedAssets)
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

    internal static void InstallEmbeddedFiles(byte[] card, string directory, int? previewLength = null)
    {
        if (!RosterCard.HasEmbeddedAssets(card))
            return;

        AauCardMetadata packed = ReadPackedAssets(card, previewLength ?? RosterCard.PreviewLength(card));

        lock (PublicationLock)
        {
            InstallFiles(directory, packed, []);
        }
    }

    internal static ClassData InstallClass(ClassData classDetails, string directory)
    {
        var roster = new Dictionary<int, RosterMember>(classDetails.Roster.Count);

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
        AauCardMetadata packed = AauCardMetadata.ReadForModel(card, preview, null) ?? throw new InvalidDataException("Could not read embedded AAU assets.");

        if (packed.HasInlineAssets)
            throw new InvalidDataException("Legacy inline character assets are not supported for extraction.");

        return packed;
    }

    private static void InstallFiles(string directory, AauCardMetadata? packed, CharacterEmbeddedAsset[] assets)
    {
        Dictionary<string, Dictionary<string, string>>? folders = OperatingSystem.IsWindows() ? null : new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        // Validate all destinations before publishing any files. Unpack only when a file is missing.
        List<AauCardMetadata.Blob>? missing = null;

        if (packed is not null)
            foreach (AauCardMetadata.Blob blob in packed.Blobs.Values)
            {
                string path = ResolveAssetPath(directory, blob.Path, folders);

                if (Assets.Files.FileExists(path))
                    continue;

                missing ??= new List<AauCardMetadata.Blob>(packed.Blobs.Count);

                missing.Add(blob with
                {
                    Path = path
                });
            }

        string[] destinations = assets.Length == 0 ? [] : new string[assets.Length];

        for (var index = 0; index < assets.Length; index++)
            destinations[index] = ResolveAssetPath(directory, AauCardMetadata.ValidateCardAsset(assets[index]), folders);

        var installed = false;

        try
        {
            if (missing is not null)
            {
                byte[] decoded = packed!.DecodedAssets;

                if (decoded.Length == 0)
                    throw new InvalidDataException("Character card blob data is truncated.");

                foreach (AauCardMetadata.Blob blob in missing)
                {
                    InstallFile(blob.Path, decoded.AsSpan(blob.DecodedOffset, blob.Length));
                    installed = true;
                }
            }

            for (var index = 0; index < assets.Length; index++)
            {
                if (Assets.Files.FileExists(destinations[index]))
                    continue;

                InstallFile(destinations[index], assets[index].Bytes);
                installed = true;
            }
        }
        finally
        {
            if (installed)
                Assets.CharacterDependencies.InvalidateLooseFiles();
        }
    }

    private static void InstallFile(string path, ReadOnlySpan<byte> bytes)
    {
        string parentDirectory = Path.GetDirectoryName(path)!;
        Assets.Files.CreateDirectory(parentDirectory);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            Assets.Files.WriteNewFile(temporary, bytes);
            Assets.Files.MoveFile(temporary, path);
        }
        catch
        {
            Assets.Files.TryDeleteFile(temporary);

            throw;
        }
    }

    internal static string AssetPath(string directory, string relative) => ResolveAssetPath(directory, AauCardMetadata.NormalizeAssetPath(relative), null);

    private static string ResolveAssetPath(string directory, ReadOnlySpan<char> normalized, Dictionary<string, Dictionary<string, string>>? folders)
    {
        string resolvedPath = directory;

        foreach (Range segment in normalized.Split('/'))
        {
            if (Assets.Files.IsLink(resolvedPath))
                throw new InvalidDataException("Character assets cannot use linked folders.");

            ReadOnlySpan<char> part = normalized[segment];

            if (folders is not null)
            {
                if (!folders.TryGetValue(resolvedPath, out Dictionary<string, string>? children))
                {
                    children = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                    foreach (InstallationEntry entry in Assets.Files.List(resolvedPath))
                        children.TryAdd(Path.GetFileName(entry.Path), entry.Path);

                    folders.Add(resolvedPath, children);
                }

                ref string? child = ref CollectionsMarshal.GetValueRefOrAddDefault(children.GetAlternateLookup<ReadOnlySpan<char>>(), part, out _);
                resolvedPath = child ??= Path.Join(resolvedPath, part);

                continue;
            }

            string nextPath = Path.Join(resolvedPath, part);

            if (!OperatingSystem.IsWindows())
                foreach (InstallationEntry entry in Assets.Files.List(resolvedPath))
                {
                    if (!Path.GetFileName(entry.Path.AsSpan()).Equals(part, StringComparison.OrdinalIgnoreCase))
                        continue;

                    nextPath = entry.Path;

                    break;
                }

            resolvedPath = nextPath;
        }

        if (Assets.Files.IsLink(resolvedPath))
            throw new InvalidDataException("Character assets cannot use linked files.");

        return resolvedPath;
    }
}