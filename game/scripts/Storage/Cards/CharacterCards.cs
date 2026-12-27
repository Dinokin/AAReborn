using System.IO.Hashing;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Cards;

internal sealed record CharacterCard(RosterMember Member, string Path, ulong Modified);

internal sealed record CharacterCardSummary(RosterCard.CatalogEntry Entry, string Path, ulong Modified, UInt128 Revision)
{
    internal string Family => Entry.Name.Family;
    internal string Given => Entry.Name.Given;
    internal int Gender => Entry.Name.Gender;
    internal int Personality => Entry.Personality;
    internal byte[] Portrait => Entry.Portrait;

    internal CharacterCard? Load() => CharacterCards.Read(Path, Revision);

    internal byte[]? ReadCover()
    {
        try
        {
            // DEVIATION: highlighting a card used to unpack its assets. Browsing must leave the installation unchanged.
            return CreatorCardFile.ReadBytes(Path, Revision);
        }
        catch (Exception error) when (CharacterCards.IsCardError(error))
        {
            return null;
        }
    }

    internal RosterMember? ReadPreview()
    {
        if (ReadCover() is not { } bytes)
            return null;

        try
        {
            // Keep the packed tail available to the model resolver until the transfer is confirmed.
            return RosterCard.ProjectPreview(bytes, System.IO.Path.GetFileName(Path));
        }
        catch (Exception error) when (CharacterCards.IsCardError(error))
        {
            return null;
        }
    }
}

internal enum CardImportResult
{
    Saved,
    NeedsConfirmation
}

internal static class CharacterCards
{
    internal static string SaveDirectory => Path.Combine(Assets.DataDirectory, "save");

    internal static string SaveDirectoryForGender(int gender) => Path.Combine(SaveDirectory, gender == 0 ? "Male" : "Female");

    internal static bool[] FindSavedCards(ReadOnlySpan<BepisCard> cards, CancellationToken cancellation)
    {
        string male = SaveDirectoryForGender(0);
        string female = SaveDirectoryForGender(1);
        IInstallationFiles files = Assets.Files;
        var found = new bool[cards.Length];

        for (var index = 0; index < cards.Length; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            string filename = cards[index].Filename;
            found[index] = files.FileExists(Path.Combine(female, filename)) || files.FileExists(Path.Combine(male, filename));
        }

        return found;
    }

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

    internal static List<CharacterCardSummary> CatalogSummaries(bool rosterOnly = false)
    {
        var summaries = new List<CharacterCardSummary>();

        foreach (string path in CatalogPaths())
        {
            try
            {
                byte[] bytes = CreatorCardFile.ReadBytes(path);
                RosterCard.CatalogEntry entry = RosterCard.ReadCatalogEntry(bytes, path.GetFile(), rosterOnly);
                summaries.Add(new CharacterCardSummary(entry, path, Modified(path), XxHash128.HashToUInt128(bytes)));
            }
            catch (Exception error) when (IsCardError(error))
            {
            }
        }

        return summaries;
    }

    private static IEnumerable<string> CatalogPaths()
    {
        foreach (string path in CardPaths(SaveDirectoryForGender(0)))
            yield return path;

        foreach (string path in CardPaths(SaveDirectoryForGender(1)))
            yield return path;
    }

    private static IEnumerable<string> CardPaths(string directory)
    {
        if (Assets.Files.IsLink(directory))
            yield break;

        IReadOnlyList<InstallationEntry> entries;

        try
        {
            entries = Assets.Files.List(directory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (InstallationEntry entry in entries.Where(IsCandidate).OrderBy(static entry => entry.Path, StringComparer.Ordinal))
            yield return entry.Path;
    }

    private static bool IsCandidate(InstallationEntry entry) => !entry.IsDirectory && !entry.IsHidden && !entry.IsLink && Path.GetExtension(entry.Path.AsSpan()).Equals(CreatorCardFile.Extension, StringComparison.OrdinalIgnoreCase);

    private static ulong Modified(string path) => (ulong)new DateTimeOffset(Assets.Files.ModifiedUtc(path)).ToUnixTimeSeconds();

    internal static bool IsCardError(Exception error) => error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException;

    internal static CharacterCard? Read(string path, UInt128? revision = null)
    {
        try
        {
            byte[] bytes = CreatorCardFile.ReadBytes(path, revision);

            RosterCard.NativeCardLayout layout = RosterCard.ReadLayout(bytes);
            RosterMember member = RosterCard.ProjectMember(bytes.AsSpan(0, layout.PreviewBytes + layout.NativeBytes), path.GetFile(), layout);
            CharacterCardAssets.InstallEmbeddedFiles(bytes, Assets.DataDirectory, layout.PreviewBytes);

            return new CharacterCard(member, path, Modified(path));
        }
        catch (Exception error) when (IsCardError(error))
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