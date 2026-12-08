using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Cards;

internal static class CreatorCardFile
{
    private sealed record PendingAsset(string Temporary, string Destination);

    internal const string Extension = ".png";
    private const int MaximumBytes = 64 * 1024 * 1024;
    private const int MaximumPreviewBytes = 16 * 1024 * 1024;
    private const int MaximumPreviewDimension = 4096;
    private const int MaximumCardNumber = 9999;
    private const int MinimumPngHeaderBytes = 24;

    internal static string SaveFromEditor(CreatorDocument document, string? previousPath, bool asNew)
    {
        string directory = CharacterCards.SaveDirectoryForGender(document.BaseGender);
        if (Assets.Files.IsLink(directory))
            throw new IOException("Cannot save cards in a linked character folder.");

        string author = document.AuthorName.Trim();
        if (author.Length > 0)
        {
            if (author.StartsWith('.') || author.EndsWith('.') || author.AsSpan().ContainsAny("<>:\"/\\|?*") || author.Any(char.IsControl) || IsReservedFolderName(author))
                throw new InvalidDataException("Choose an author name that can be used as a folder name.");

            directory = Path.Combine(directory, author);
            if (Assets.Files.IsLink(directory))
                throw new IOException("Cannot save cards in a linked author folder.");
        }

        bool changedFolder = previousPath is not null &&
            !string.Equals(Path.GetFullPath(Path.GetDirectoryName(previousPath)!), Path.GetFullPath(directory), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        if (asNew || changedFolder)
            document.Id = Guid.NewGuid().ToString("N");

        return Save(document, directory, asNew || changedFolder ? null : previousPath);
    }

    internal static bool IsReservedFolderName(string author)
    {
        int extension = author.IndexOf('.');
        var stem = (extension < 0 ? author.AsSpan() : author.AsSpan(0, extension)).TrimEnd();
        if (stem.Length == 4 && "123456789¹²³".Contains(stem[3]))
            return stem[..3].Equals("COM", StringComparison.OrdinalIgnoreCase) || stem[..3].Equals("LPT", StringComparison.OrdinalIgnoreCase);

        return stem.ToString().ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$";
    }

    internal static CreatorDocument Read(string path)
    {
        byte[] cardBytes = ReadBytes(path);
        string filename = Path.GetFileName(path);

        return CreatorDocument.Import(cardBytes, filename);
    }

    internal static CreatorDocument LoadForEditor(string path)
    {
        var document = Read(path);
        CharacterCardAssets.InstallEmbeddedFiles(document.ImportedCard, Assets.DataDirectory);

        return document;
    }

    internal static byte[] ReadBytes(string path)
    {
        using var stream = Path.IsPathFullyQualified(path) ? File.OpenRead(path) : Assets.Files.OpenRead(path);
        if (stream.Length > MaximumBytes)
        {
            throw new InvalidDataException("Character card is too large.");
        }

        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);

        return bytes;
    }

    internal static byte[] ReadPortableCard(string path)
    {
        var document = Read(path);
        document.EmbedCharacterAssets = true;
        var card = CharacterCardAssets.BuildCard(document, Assets.DataDirectory, document.ImportedCard, packImportedCard: true);
        if (card.Bytes.Length > MaximumBytes)
            throw new InvalidDataException("Character card is too large.");

        return card.Bytes;
    }

    internal static string Save(CreatorDocument document, string directory, string? overwrite = null)
    {
        Assets.Files.CreateDirectory(directory);
        string path;
        if (overwrite is null)
        {
            path = NewCardPath(directory, document.BaseGender);
        }
        else
        {
            path = overwrite;
        }

        if (!Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Cards must be saved in the character directory.");
        }

        string parentDirectory = Path.GetDirectoryName(path)!;
        string fullParentDirectory = Path.GetFullPath(parentDirectory);
        string fullDirectory = Path.GetFullPath(directory);
        if (!fullParentDirectory.Equals(fullDirectory, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Cards must be saved in the character directory.");
        }

        if (overwrite is null && Assets.Files.FileExists(path))
        {
            throw new IOException("A card with this identifier already exists. Use Save as New.");
        }

        if (Assets.Files.IsLink(path))
        {
            throw new IOException("Cannot overwrite a linked character card.");
        }

        ValidatePreview(document.Cover);

        lock (CharacterCardAssets.PublicationLock)
        {
            byte[]? existingCard = null;
            if (overwrite is not null && Assets.Files.FileExists(path))
            {
                existingCard = ReadBytes(path);
                CreatorDocument.ValidateOverwrite(existingCard);
            }

            var composed = CharacterCardAssets.BuildCard(document, Assets.DataDirectory, existingCard);
            if (composed.Bytes.Length > MaximumBytes)
                throw new InvalidDataException("Character card is too large.");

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
            foreach (var asset in card.LooseAssets)
            {
                string destination = CharacterCardAssets.AssetPath(Assets.DataDirectory, asset.Path);
                if (!destinations.Add(destination) || Assets.Files.FileExists(destination))
                    continue;

                Assets.Files.CreateDirectory(Path.GetDirectoryName(destination)!);
                string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
                staged.Add(new(temporary, destination));
                Assets.Files.WriteNewFile(temporary, asset.Bytes);
            }

            foreach (var asset in staged)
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
            foreach (var asset in staged)
                Assets.Files.TryDeleteFile(asset.Temporary);

            Assets.Files.TryDeleteFile(temporaryPath);
        }
    }

    private static string NewCardPath(string directory, int gender)
    {
        string genderCode = gender == 0 ? "m" : "f";
        var filenames = Assets.Files.FilesIn(directory).Select(
            path => Path.GetFileName(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int cardNumber = 1; cardNumber <= MaximumCardNumber; cardNumber++)
        {
            FormattableString filename = $"aar_{genderCode}_{cardNumber:D4}{Extension}";
            string name = FormattableString.Invariant(filename);
            if (!filenames.Contains(name))
            {
                return Path.Combine(directory, name);
            }
        }

        throw new IOException("All four-digit character card filenames are already in use.");
    }

    private static void ValidatePreview(byte[] previewBytes)
    {
        if (previewBytes.Length == 0)
            throw new InvalidDataException("A card preview image is required before saving.");

        if (previewBytes.Length > MaximumPreviewBytes || RosterCard.PreviewLength(previewBytes) != previewBytes.Length || previewBytes.Length < MinimumPngHeaderBytes)
        {
            throw new InvalidDataException("Invalid character preview image.");
        }

        var dimensions = RosterCard.ReadPngDimensions(previewBytes);
        if (dimensions.Width is < 1 or > MaximumPreviewDimension || dimensions.Height is < 1 or > MaximumPreviewDimension)
        {
            throw new InvalidDataException("Character preview is too large.");
        }
    }
}
