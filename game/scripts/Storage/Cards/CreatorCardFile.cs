using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Characters.Creator;
using AAReborn.Formats.Images;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Cards;

internal static class CreatorCardFile
{
    internal static string SaveFromEditor(CreatorDocument document, string? previousPath, bool asNew)
    {
        string directory = CharacterCards.SaveDirectoryForGender(document.BaseGender != 0);

        if (Assets.Files.IsLink(directory))
            throw new IOException("Cannot save cards in a linked character folder.");

        bool changedFolder = previousPath is not null && !string.Equals(Path.GetFullPath(Path.GetDirectoryName(previousPath)!), Path.GetFullPath(directory), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        if (asNew || changedFolder)
            document.Id = Guid.NewGuid().ToString("N");

        return Save(document, directory, asNew || changedFolder ? null : previousPath);
    }

    private static CreatorDocument Read(string path, UInt128? revision = null)
    {
        byte[] cardBytes = CharacterCards.ReadBytes(path, revision);
        string filename = Path.GetFileName(path);

        return CreatorDocument.Import(cardBytes, filename);
    }

    internal static CreatorDocument LoadForEditor(string path, UInt128? revision = null)
    {
        CreatorDocument document = Read(path, revision);
        CardAssetInstaller.InstallEmbeddedFiles(document.ImportedCard, Assets.DataDirectory);

        return document;
    }

    internal static byte[] ReadPortableCard(string path)
    {
        CreatorDocument document = Read(path);
        document.EmbedCharacterAssets = true;

        return BuildCard(document, Assets.DataDirectory, document.ImportedCard, true).Bytes;
    }

    private static ComposedCreatorCard BuildCard(CreatorDocument document, string directory, byte[]? existingCard, bool packImportedCard = false)
    {
        return document.ComposeSavedCard(ReadLooseAsset, CharacterEyeTextures.ReadPackedIris, existingCard, packImportedCard);

        byte[]? ReadLooseAsset(string asset) => CharacterAssetFiles.ReadAsset(directory, asset);
    }

    private static string Save(CreatorDocument document, string directory, string? overwrite)
    {
        Assets.Files.CreateDirectory(directory);
        string path;

        if (overwrite is null)
            path = NewCardPath(directory, document.BaseGender);
        else
            path = overwrite;

        if (!Path.GetExtension(path).Equals(CharacterCards.Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Cards must be saved in the character directory.");

        string parentDirectory = Path.GetDirectoryName(path)!;
        string fullParentDirectory = Path.GetFullPath(parentDirectory);
        string fullDirectory = Path.GetFullPath(directory);

        if (!fullParentDirectory.Equals(fullDirectory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Cards must be saved in the character directory.");

        if (overwrite is null && Assets.Files.FileExists(path))
            throw new IOException("A card with this identifier already exists. Use Save as New.");

        if (Assets.Files.IsLink(path))
            throw new IOException("Cannot overwrite a linked character card.");

        ValidatePreview(document.Cover);

        lock (CharacterAssetFiles.PublicationLock)
        {
            byte[]? existingCard = null;

            if (overwrite is not null && Assets.Files.FileExists(path))
            {
                existingCard = CharacterCards.ReadBytes(path);
                CreatorDocument.ValidateOverwrite(existingCard);
            }

            ComposedCreatorCard composed = BuildCard(document, Assets.DataDirectory, existingCard);

            Publish(composed, path, overwrite is not null);
        }

        return path;
    }

    private static void Publish(ComposedCreatorCard card, string path, bool overwrite)
    {
        var staged = new List<PendingAsset>();
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var published = new List<string>();
        string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            Assets.Files.WriteNewFile(temporaryPath, card.Bytes);

            foreach (CharacterEmbeddedAsset asset in card.LooseAssets)
            {
                string destination = CharacterAssetFiles.AssetPath(Assets.DataDirectory, asset.Path);

                if (!destinations.Add(destination) || Assets.Files.FileExists(destination))
                    continue;

                Assets.Files.CreateDirectory(Path.GetDirectoryName(destination)!);
                string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                staged.Add(new PendingAsset(temporary, destination));
                Assets.Files.WriteNewFile(temporary, asset.Bytes);
            }

            foreach (PendingAsset asset in staged)
            {
                Assets.Files.MoveFile(asset.Temporary, asset.Destination);
                published.Add(asset.Destination);
            }

            Assets.Files.MoveFile(temporaryPath, path, overwrite);
        }
        catch
        {
            foreach (string destination in published)
                Assets.Files.TryDeleteFile(destination);

            throw;
        }
        finally
        {
            if (published.Count > 0)
                Assets.CharacterDependencies.InvalidateLooseFiles();

            foreach (PendingAsset asset in staged)
                Assets.Files.TryDeleteFile(asset.Temporary);

            Assets.Files.TryDeleteFile(temporaryPath);
        }
    }

    private static string NewCardPath(string directory, int gender)
    {
        string genderCode = gender == 0 ? "m" : "f";
        var filenames = Assets.Files.FilesIn(directory).Select(path => Path.GetFileName(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (var cardNumber = 1;; cardNumber++)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"aar_{genderCode}_{cardNumber:D4}{CharacterCards.Extension}");

            if (!filenames.Contains(name))
                return Path.Combine(directory, name);
        }
    }

    private static void ValidatePreview(byte[] previewBytes)
    {
        if (previewBytes.Length == 0)
            throw new InvalidDataException("A card preview image is required before saving.");

        if (!PngFormat.IsBoundedPng(previewBytes, int.MaxValue) || RosterCard.PreviewLength(previewBytes) != previewBytes.Length)
            throw new InvalidDataException("Invalid character preview image.");
    }

    private sealed record PendingAsset(string Temporary, string Destination);
}