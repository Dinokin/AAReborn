using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Cards;

internal sealed record CharacterCard(RosterMember Member, string Path, ulong Modified);

internal static class CharacterCards
{
    private static string SaveDirectory
    {
        get
        {
            return Path.Combine(Assets.DataDirectory, "save");
        }
    }

    internal static string SaveDirectoryForGender(int gender)
    {
        return Path.Combine(SaveDirectory, gender == 0 ? "Male" : "Female");
    }

    internal static List<CharacterCard> Catalog()
    {
        var cards = new List<CharacterCard>();
        foreach (var directory in new[]
        {
            "Male",
            "Female"
        })
        {
            var path = Path.Combine(SaveDirectory, directory);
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

            foreach (var entry in entries.OrderBy(static entry => entry.Path, StringComparer.Ordinal))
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
            var member = RosterCard.ReadNative(bytes, filename);

            ulong modifiedAt = (ulong)new DateTimeOffset(Assets.Files.ModifiedUtc(path)).ToUnixTimeSeconds();

            return new(member, path, modifiedAt);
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
