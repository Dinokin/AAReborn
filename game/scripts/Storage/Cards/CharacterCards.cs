using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Cards;

internal sealed record CharacterCard(RosterMember Member, string Path, ulong Modified);

internal enum CardImportResult
{
    Saved,
    NeedsConfirmation
}

internal static class CharacterCards
{
    private static string SaveDirectory => Path.Combine(Assets.DataDirectory, "save");

    internal static string SaveDirectoryForGender(int gender) => Path.Combine(SaveDirectory, gender == 0 ? "Male" : "Female");

    internal static CardImportResult ImportBepisCard(BepisCard card, byte[] bytes, bool overwrite, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();

        if (!RosterCard.IsBoundedPng(bytes, int.MaxValue))
            throw new InvalidDataException("Invalid character card preview.");

        // Validate the native layout without projecting a second copy of the bundled assets.
        string directory = SaveDirectoryForGender(RosterCard.ReadLayout(bytes).Gender);
        string path = Path.Combine(directory, card.Filename);
        IInstallationFiles files = Assets.Files;

        if (files.IsLink(SaveDirectory) || files.IsLink(directory) || files.IsLink(path))
            throw new IOException("Cannot save a card through a link.");

        if (!overwrite && files.FileExists(path))
            return CardImportResult.NeedsConfirmation;

        files.CreateDirectory(directory);
        string staging = Path.Combine(directory, $".aareborn-{Guid.NewGuid():N}.tmp");

        try
        {
            files.WriteNewFile(staging, bytes);
            cancellation.ThrowIfCancellationRequested();
            files.MoveFile(staging, path, overwrite);
        }
        catch
        {
            files.TryDeleteFile(staging);

            throw;
        }

        return CardImportResult.Saved;
    }

    internal static List<CharacterCard> Catalog()
    {
        var cards = new List<CharacterCard>();

        foreach (string directory in new[]
        {
            "Male", "Female"
        })
        {
            string path = Path.Combine(SaveDirectory, directory);

            foreach (string cardPath in CardPaths(path))
            {
                if (Read(cardPath) is { } card)
                    cards.Add(card);
            }
        }

        return cards;
    }

    private static IEnumerable<string> CardPaths(string directory)
    {
        if (Assets.Files.IsLink(directory))
            yield break;

        var directories = new Queue<string>();
        directories.Enqueue(directory);

        while (directories.TryDequeue(out string? current))
        {
            IReadOnlyList<InstallationEntry> entries;

            try
            {
                entries = Assets.Files.List(current);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (InstallationEntry entry in entries.OrderBy(static entry => entry.Path, StringComparer.Ordinal))
            {
                if (entry.IsHidden || entry.IsLink)
                    continue;

                if (entry.IsDirectory)
                    directories.Enqueue(entry.Path);
                else if (Path.GetExtension(entry.Path).Equals(CreatorCardFile.Extension, StringComparison.OrdinalIgnoreCase))
                    yield return entry.Path;
            }
        }
    }

    private static CharacterCard? Read(string path)
    {
        try
        {
            byte[] bytes = CreatorCardFile.ReadBytes(path);
            string filename = path.GetFile();
            RosterMember member = RosterCard.ReadNative(bytes, filename);

            var modifiedAt = (ulong)new DateTimeOffset(Assets.Files.ModifiedUtc(path)).ToUnixTimeSeconds();

            return new CharacterCard(member, path, modifiedAt);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    internal static CharacterCard? FindTransferCard(string dataDirectory, bool female, string filename, Predicate<RosterMember>? matches = null)
    {
        if (filename.Length == 0 || filename is "." or ".." || filename.AsSpan().IndexOfAny("/\\:\0") >= 0)
            return null;

        string directory = female ? "Female" : "Male";
        string saveDirectory = Path.Combine(dataDirectory, "save");
        string path = Path.Combine(saveDirectory, directory);

        if (Assets.Files.IsLink(path))
            return null;

        string exact = Path.Combine(path, filename);

        if (Assets.Files.FileExists(exact) && !Assets.Files.IsLink(exact) && Read(exact) is { } direct && (matches is null || matches(direct.Member)))
            return direct;

        foreach (string candidate in CardPaths(path))
        {
            if (!Path.GetFileName(candidate).Equals(filename, StringComparison.OrdinalIgnoreCase) || candidate == exact)
                continue;

            if (Read(candidate) is { } card && (matches is null || matches(card.Member)))
                return card;
        }

        return null;
    }
}