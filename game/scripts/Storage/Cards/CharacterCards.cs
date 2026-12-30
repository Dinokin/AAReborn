using System.IO.Hashing;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Installation;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Storage.Cards;

internal sealed record CharacterCard(RosterMember Member, string Path, ulong Modified);

internal static class CharacterCards
{
    internal const string Extension = ".png";

    internal static string SaveDirectory => Path.Combine(Assets.DataDirectory, "save");

    internal static string SaveDirectoryForGender(bool female) => Path.Combine(SaveDirectory, female ? "Female" : "Male");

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

    internal static List<CharacterCardSummary> CatalogSummaries()
    {
        var summaries = new List<CharacterCardSummary>();

        foreach (string path in CatalogPaths())
        {
            try
            {
                byte[] bytes = ReadBytes(path);
                RosterCard.CatalogEntry entry = RosterCard.ReadCatalogEntry(bytes, path.GetFile());
                summaries.Add(new CharacterCardSummary(entry, path, Modified(path), XxHash128.HashToUInt128(bytes)));
            }
            catch (Exception error) when (IsCardError(error))
            {
            }
        }

        return summaries;
    }

    internal static IEnumerable<string> CatalogPaths()
    {
        foreach (string path in CardPaths(SaveDirectoryForGender(false)))
            yield return path;

        foreach (string path in CardPaths(SaveDirectoryForGender(true)))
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

    private static bool IsCandidate(InstallationEntry entry) => !entry.IsDirectory && !entry.IsHidden && !entry.IsLink && Path.GetExtension(entry.Path.AsSpan()).Equals(Extension, StringComparison.OrdinalIgnoreCase);

    private static ulong Modified(string path) => (ulong)new DateTimeOffset(Assets.Files.ModifiedUtc(path)).ToUnixTimeSeconds();

    internal static bool IsCardError(Exception error) => error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException;

    internal static CharacterCard? Read(string path, UInt128? revision = null, HashSet<RosterCard.RosterName>? occupiedNames = null)
    {
        try
        {
            byte[] bytes = ReadBytes(path, revision);
            RosterCard.NativeCardLayout layout = RosterCard.ReadLayout(bytes);

            if (occupiedNames is not null && occupiedNames.Contains(RosterCard.ReadRosterName(bytes.AsSpan(layout.PreviewBytes, layout.NativeBytes))))
                return null;

            RosterMember member = RosterCard.ProjectMember(bytes.AsSpan(0, layout.PreviewBytes + layout.NativeBytes), path.GetFile(), layout);
            CardAssetInstaller.InstallEmbeddedFiles(bytes, Assets.DataDirectory, layout.PreviewBytes);

            return new CharacterCard(member, path, Modified(path));
        }
        catch (Exception error) when (IsCardError(error))
        {
            return null;
        }
    }

    internal static CharacterCard? FindTransferCard(bool female, string filename, Predicate<RosterMember>? matches = null)
    {
        if (filename.Length == 0 || filename is "." or ".." || filename.AsSpan().IndexOfAny("/\\:\0") >= 0)
            return null;

        string path = SaveDirectoryForGender(female);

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