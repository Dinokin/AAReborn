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
            if (Assets.Files.IsLink(path))
                continue;

            foreach (var cardPath in (Assets.Files.TryVisibleFilesIn(path) ?? []).Order(StringComparer.Ordinal))
            {
                if (!Path.GetExtension(cardPath).Equals(CreatorCardFile.Extension, StringComparison.OrdinalIgnoreCase) || Assets.Files.IsLink(cardPath))
                {
                    continue;
                }

                if (Read(cardPath) is { } card)
                {
                    cards.Add(card);
                }
            }
        }

        return cards;
    }

    private static CharacterCard? Read(string path)
    {
        try
        {
            byte[] bytes = CreatorCardFile.ReadBytes(path);
            string filename = path.GetFile();
            var member = RosterCard.ReadNative(bytes, filename).Member;

            ulong modifiedAt = (ulong)new DateTimeOffset(Assets.Files.ModifiedUtc(path)).ToUnixTimeSeconds();

            return new(member, path, modifiedAt);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    internal static CharacterCard? FindTransferCard(string dataDirectory, bool female, string filename)
    {
        if (filename.Length == 0 || filename is "." or ".." || filename.IndexOfAny(['/', '\\', ':', '\0']) >= 0)
            return null;

        string directory = female ? "Female" : "Male";
        string saveDirectory = Path.Combine(dataDirectory, "save");
        string path = Path.Combine(saveDirectory, directory);
        if (Assets.Files.IsLink(path))
            return null;

        string exact = Path.Combine(path, filename);
        string? found = Assets.Files.FileExists(exact) ? exact
            : Assets.Files.TryVisibleFilesIn(path)?.Order(StringComparer.Ordinal).FirstOrDefault(file => Path.GetFileName(file).Equals(filename, StringComparison.OrdinalIgnoreCase));

        return found is not null && !Assets.Files.IsLink(found) ? Read(found) : null;
    }
}
