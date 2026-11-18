using System.Buffers.Binary;

internal static class CreatorCardFile
{
    internal const string Extension = ".png";
    private const int MaximumBytes = 64 * 1024 * 1024;
    private const int MaximumPreviewBytes = 16 * 1024 * 1024;
    private const int MaximumPreviewDimension = 4096;
    private const int MaximumCardNumber = 9999;
    private const int PngWidthOffset = 16;
    private const int PngHeightOffset = 20;
    private const int MinimumPngHeaderBytes = 24;

    internal static CreatorDocument Read(string path)
    {
        byte[] bytes = ReadBytes(path);
        string filename = Path.GetFileName(path);

        return CreatorDocument.Import(bytes, filename);
    }

    internal static byte[] ReadBytes(string path)
    {
        if (new FileInfo(path).Length > MaximumBytes)
        {
            throw new InvalidDataException("Character card is too large.");
        }

        return File.ReadAllBytes(path);
    }

    internal static string Save(CreatorDocument document, string directory, string? overwrite = null)
    {
        Directory.CreateDirectory(directory);
        string path;
        if (overwrite is null)
        {
            path = NewCardPath(directory, document.Gender);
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

        if (overwrite is null && File.Exists(path))
        {
            throw new IOException("A card with this identifier already exists. Use Save as New.");
        }

        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Cannot overwrite a linked character card.");
        }

        if (overwrite is not null && File.Exists(path))
        {
            Read(path);
        }

        ValidatePreview(document.Cover);
        if (document.Cover.Length == 0)
        {
            throw new InvalidDataException("A card preview image is required before saving.");
        }

        byte[] bytes = CharacterCardAssets.BuildCard(document, Assets.DataDirectory);
        if (bytes.Length > MaximumBytes)
        {
            throw new InvalidDataException("Character card is too large.");
        }

        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite is not null);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        return path;
    }

    private static string NewCardPath(string directory, int gender)
    {
        string genderCode = gender == 0 ? "m" : "f";
        var filenames = Directory.EnumerateFiles(directory).Select(
            path => Path.GetFileName(path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int number = 1; number <= MaximumCardNumber; number++)
        {
            FormattableString filename = $"aar_{genderCode}_{number:D4}{Extension}";
            string name = FormattableString.Invariant(filename);
            if (!filenames.Contains(name))
            {
                return Path.Combine(directory, name);
            }
        }

        throw new IOException("All four-digit character card filenames are already in use.");
    }

    private static void ValidatePreview(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return;
        }

        if (bytes.Length > MaximumPreviewBytes || RosterCard.PreviewLength(bytes) != bytes.Length || bytes.Length < MinimumPngHeaderBytes)
        {
            throw new InvalidDataException("Invalid character preview image.");
        }

        var widthBytes = bytes.AsSpan(PngWidthOffset);
        var heightBytes = bytes.AsSpan(PngHeightOffset);
        int width = BinaryPrimitives.ReadInt32BigEndian(widthBytes);
        int height = BinaryPrimitives.ReadInt32BigEndian(heightBytes);
        if (width is < 1 or > MaximumPreviewDimension || height is < 1 or > MaximumPreviewDimension)
        {
            throw new InvalidDataException("Character preview is too large.");
        }
    }
}
