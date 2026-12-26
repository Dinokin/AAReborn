using System.Globalization;
using System.IO.Hashing;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Installation;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Storage.Cards;

internal static class CreatorCardFile
{
    internal const string Extension = ".png";

    internal static string SaveFromEditor(CreatorDocument document, string? previousPath, bool asNew)
    {
        string directory = CharacterCards.SaveDirectoryForGender(document.BaseGender);

        if (Assets.Files.IsLink(directory))
            throw new IOException("Cannot save cards in a linked character folder.");

        bool changedFolder = previousPath is not null && !string.Equals(Path.GetFullPath(Path.GetDirectoryName(previousPath)!), Path.GetFullPath(directory), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        if (asNew || changedFolder)
            document.Id = Guid.NewGuid().ToString("N");

        return Save(document, directory, asNew || changedFolder ? null : previousPath);
    }

    internal static CreatorDocument Read(string path, UInt128? revision = null)
    {
        byte[] cardBytes = ReadBytes(path, revision);
        string filename = Path.GetFileName(path);

        return CreatorDocument.Import(cardBytes, filename);
    }

    internal static CreatorDocument LoadForEditor(string path, UInt128? revision = null)
    {
        CreatorDocument document = Read(path, revision);
        CharacterCardAssets.InstallEmbeddedFiles(document.ImportedCard, Assets.DataDirectory);

        return document;
    }

    internal static byte[] ReadBytes(string path, UInt128? revision = null)
    {
        byte[] bytes;

        if (path.StartsWith("content://", StringComparison.Ordinal))
        {
            bytes = FileAccess.GetFileAsBytes(path);
        }
        else
        {
            using FileStream stream = Path.IsPathFullyQualified(path) ? File.OpenRead(path) : Assets.Files.OpenRead(path);
            long length = stream.Length;

            if (length > Array.MaxLength)
                throw new InvalidDataException("Character card is too large.");

            bytes = GC.AllocateUninitializedArray<byte>((int)length);
            stream.ReadExactly(bytes);
        }

        if (revision.HasValue && XxHash128.HashToUInt128(bytes) != revision.Value)
            throw new InvalidDataException("This card changed. Reopen the card list.");

        return bytes;
    }

    internal static byte[] ReadPortableCard(string path)
    {
        CreatorDocument document = Read(path);
        document.EmbedCharacterAssets = true;

        return CharacterCardAssets.BuildCard(document, Assets.DataDirectory, document.ImportedCard, true).Bytes;
    }

    internal static string Save(CreatorDocument document, string directory, string? overwrite = null)
    {
        Assets.Files.CreateDirectory(directory);
        string path;

        if (overwrite is null)
            path = NewCardPath(directory, document.BaseGender);
        else
            path = overwrite;

        if (!Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase))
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

        lock (CharacterCardAssets.PublicationLock)
        {
            byte[]? existingCard = null;

            if (overwrite is not null && Assets.Files.FileExists(path))
            {
                existingCard = ReadBytes(path);
                CreatorDocument.ValidateOverwrite(existingCard);
            }

            ComposedCreatorCard composed = CharacterCardAssets.BuildCard(document, Assets.DataDirectory, existingCard);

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
                string destination = CharacterCardAssets.AssetPath(Assets.DataDirectory, asset.Path);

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
            var name = string.Create(CultureInfo.InvariantCulture, $"aar_{genderCode}_{cardNumber:D4}{Extension}");

            if (!filenames.Contains(name))
                return Path.Combine(directory, name);
        }
    }

    private static void ValidatePreview(byte[] previewBytes)
    {
        if (previewBytes.Length == 0)
            throw new InvalidDataException("A card preview image is required before saving.");

        if (!RosterCard.IsBoundedPng(previewBytes, int.MaxValue) || RosterCard.PreviewLength(previewBytes) != previewBytes.Length)
            throw new InvalidDataException("Invalid character preview image.");
    }

    private sealed record PendingAsset(string Temporary, string Destination);
}